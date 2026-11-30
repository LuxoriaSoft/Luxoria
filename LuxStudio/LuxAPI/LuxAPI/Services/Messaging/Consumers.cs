using LuxAPI.DAL;
using LuxAPI.Hubs;
using LuxAPI.Models.Messaging;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LuxAPI.Services.Messaging
{
    public sealed class EmailConsumer : RabbitMqConsumerBase<EmailMessage>
    {
        public EmailConsumer(RabbitMqConnection c, IMessagePublisher p, IOptions<RabbitMqOptions> o, IServiceScopeFactory s, ILogger<EmailConsumer> l)
            : base(c, p, o, s, l) { }

        protected override string Queue => Topology.EmailQueue;
        protected override string RoutingKey => Topology.EmailKey;

        protected override Task HandleAsync(EmailMessage m, IServiceProvider sp, CancellationToken ct)
        {
            var email = sp.GetRequiredService<EmailService>();
            var a = m.Args;
            return m.Kind switch
            {
                EmailKind.Mention => email.SendMentionEmailAsync(m.To, a[0], a[1]),
                EmailKind.ResetPassword => email.SendResetPasswordEmailAsync(m.To, a[0]),
                EmailKind.VerificationCode => email.SendVerificationCodeAsync(m.To, a[0], a[1], Guid.Parse(a[2])),
                EmailKind.RegistrationInvitation => email.SendRegistrationInvitationAsync(m.To, a[0], a[1], a[2]),
                EmailKind.AccessGranted => email.SendAccessGrantedNotificationAsync(m.To, a[0], a[1], a[2]),
                _ => throw new InvalidOperationException($"Unknown email kind {m.Kind}")
            };
        }
    }

    public sealed class NotificationConsumer : RabbitMqConsumerBase<NotificationMessage>
    {
        public NotificationConsumer(RabbitMqConnection c, IMessagePublisher p, IOptions<RabbitMqOptions> o, IServiceScopeFactory s, ILogger<NotificationConsumer> l)
            : base(c, p, o, s, l) { }

        protected override string Queue => Topology.NotificationQueue;
        protected override string RoutingKey => Topology.NotifyKey;

        protected override Task HandleAsync(NotificationMessage m, IServiceProvider sp, CancellationToken ct)
        {
            var hub = sp.GetRequiredService<IHubContext<ChatHub>>();
            return hub.Clients.Group(m.CollectionId.ToString())
                .SendCoreAsync(m.Event, m.Payload.Select(NotificationPayload.Unwrap).ToArray()!, ct);
        }
    }

    public sealed class PhotoProcessingConsumer : RabbitMqConsumerBase<PhotoUploadedMessage>
    {
        public const string BucketName = "photos-bucket";

        public PhotoProcessingConsumer(RabbitMqConnection c, IMessagePublisher p, IOptions<RabbitMqOptions> o, IServiceScopeFactory s, ILogger<PhotoProcessingConsumer> l)
            : base(c, p, o, s, l) { }

        protected override string Queue => Topology.PhotoQueue;
        protected override string RoutingKey => Topology.PhotoKey;

        protected override async Task HandleAsync(PhotoUploadedMessage m, IServiceProvider sp, CancellationToken ct)
        {
            var minio = sp.GetRequiredService<MinioService>();
            var db = sp.GetRequiredService<AppDbContext>();
            var hub = sp.GetRequiredService<IHubContext<ChatHub>>();

            // Verify the stored object is readable; throwing triggers retry then dead-letter.
            await using var stream = await minio.GetFileAsync(BucketName, m.ObjectName)
                ?? throw new InvalidOperationException($"Object {m.ObjectName} not found in storage");

            var photo = await db.Photos.FirstOrDefaultAsync(p => p.Id == m.PhotoId, ct);
            if (photo == null)
            {
                Logger.LogWarning("Photo {PhotoId} no longer exists, skipping", m.PhotoId);
                return;
            }

            // Hook for heavier work (thumbnails, metadata extraction) goes here.
            await hub.Clients.Group(m.CollectionId.ToString())
                .SendAsync("PhotoProcessed", m.PhotoId, ct);
        }
    }

    public sealed class MaintenanceConsumer : RabbitMqConsumerBase<CleanupMessage>
    {
        public MaintenanceConsumer(RabbitMqConnection c, IMessagePublisher p, IOptions<RabbitMqOptions> o, IServiceScopeFactory s, ILogger<MaintenanceConsumer> l)
            : base(c, p, o, s, l) { }

        protected override string Queue => Topology.MaintenanceQueue;
        protected override string RoutingKey => Topology.CleanupKey;

        protected override async Task HandleAsync(CleanupMessage m, IServiceProvider sp, CancellationToken ct)
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            var expired = await db.PendingRegistrations.Where(p => p.ExpiresAt < now).ToListAsync(ct);
            if (expired.Count == 0) return;

            db.PendingRegistrations.RemoveRange(expired);
            await db.SaveChangesAsync(ct);
            Logger.LogInformation("Purge : {Count} enregistrements expirés supprimés", expired.Count);
        }
    }

    internal static class NotificationPayload
    {
        /// <summary>Payload items arrive as JsonElement; hand SignalR plain values.</summary>
        public static object? Unwrap(object? o) => o is System.Text.Json.JsonElement e
            ? e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => e.GetString(),
                System.Text.Json.JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.False => false,
                System.Text.Json.JsonValueKind.Null => null,
                _ => e.Clone()
            }
            : o;
    }
}
