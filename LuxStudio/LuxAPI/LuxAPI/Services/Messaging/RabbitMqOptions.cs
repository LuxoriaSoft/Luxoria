namespace LuxAPI.Services.Messaging
{
    public class RabbitMqOptions
    {
        public const string Section = "RabbitMQ";
        public string Host { get; set; } = "";
        public int Port { get; set; } = 5672;
        public string Username { get; set; } = "";
        public string Password { get; set; } = "";
        public string VHost { get; set; } = "/";
        /// <summary>If the broker is unreachable, send emails directly instead of failing.</summary>
        public bool FallbackInline { get; set; } = false;
        public int MaxAttempts { get; set; } = 5;
    }

    public static class Topology
    {
        public const string Exchange = "lux.events";
        public const string DeadLetterExchange = "lux.dlx";

        public const string EmailQueue = "lux.email";
        public const string NotificationQueue = "lux.notification";
        public const string PhotoQueue = "lux.photo.process";
        public const string MaintenanceQueue = "lux.maintenance";

        public const string EmailKey = "email.send";
        public const string NotifyKey = "notify.collection";
        public const string PhotoKey = "photo.uploaded";
        public const string CleanupKey = "maintenance.cleanup";

        public static readonly (string Queue, string Key)[] Bindings =
        {
            (EmailQueue, "email.*"),
            (NotificationQueue, "notify.*"),
            (PhotoQueue, PhotoKey),
            (MaintenanceQueue, CleanupKey),
        };
    }
}
