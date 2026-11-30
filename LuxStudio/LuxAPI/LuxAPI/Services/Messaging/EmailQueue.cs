using LuxAPI.Models.Messaging;
using Microsoft.Extensions.Options;

namespace LuxAPI.Services.Messaging
{
    /// <summary>Queues emails instead of sending them in the request. Mirrors EmailService's API.</summary>
    public interface IEmailQueue
    {
        string FrontEndUrl { get; }
        Task SendMentionEmailAsync(string toEmail, string fromEmail, string message);
        Task SendResetPasswordEmailAsync(string toEmail, string resetLink);
        Task SendVerificationCodeAsync(string toEmail, string toName, string code, Guid pendingId);
        Task SendRegistrationInvitationAsync(string toEmail, string collectionName, string registrationUrl, string invitedBy);
        Task SendAccessGrantedNotificationAsync(string toEmail, string collectionName, string collectionUrl, string invitedBy);
    }

    public sealed class EmailQueue : IEmailQueue
    {
        private readonly IMessagePublisher _publisher;
        private readonly EmailService _direct;
        private readonly RabbitMqOptions _opt;
        private readonly ILogger<EmailQueue> _logger;

        public EmailQueue(IMessagePublisher publisher, EmailService direct, IOptions<RabbitMqOptions> opt, ILogger<EmailQueue> logger)
        {
            _publisher = publisher;
            _direct = direct;
            _opt = opt.Value;
            _logger = logger;
        }

        public string FrontEndUrl => _direct.FrontEndUrl;

        public Task SendMentionEmailAsync(string toEmail, string fromEmail, string message) =>
            Enqueue(new EmailMessage(EmailKind.Mention, toEmail, new[] { fromEmail, message }),
                () => _direct.SendMentionEmailAsync(toEmail, fromEmail, message));

        public Task SendResetPasswordEmailAsync(string toEmail, string resetLink) =>
            Enqueue(new EmailMessage(EmailKind.ResetPassword, toEmail, new[] { resetLink }),
                () => _direct.SendResetPasswordEmailAsync(toEmail, resetLink));

        public Task SendVerificationCodeAsync(string toEmail, string toName, string code, Guid pendingId) =>
            Enqueue(new EmailMessage(EmailKind.VerificationCode, toEmail, new[] { toName, code, pendingId.ToString() }),
                () => _direct.SendVerificationCodeAsync(toEmail, toName, code, pendingId));

        public Task SendRegistrationInvitationAsync(string toEmail, string collectionName, string registrationUrl, string invitedBy) =>
            Enqueue(new EmailMessage(EmailKind.RegistrationInvitation, toEmail, new[] { collectionName, registrationUrl, invitedBy }),
                () => _direct.SendRegistrationInvitationAsync(toEmail, collectionName, registrationUrl, invitedBy));

        public Task SendAccessGrantedNotificationAsync(string toEmail, string collectionName, string collectionUrl, string invitedBy) =>
            Enqueue(new EmailMessage(EmailKind.AccessGranted, toEmail, new[] { collectionName, collectionUrl, invitedBy }),
                () => _direct.SendAccessGrantedNotificationAsync(toEmail, collectionName, collectionUrl, invitedBy));

        private async Task Enqueue(EmailMessage message, Func<Task> inlineFallback)
        {
            try
            {
                await _publisher.PublishAsync(Topology.EmailKey, message);
            }
            catch (Exception ex) when (_opt.FallbackInline)
            {
                _logger.LogError(ex, "RabbitMQ publish failed, sending {Kind} email inline", message.Kind);
                await inlineFallback();
            }
        }
    }
}
