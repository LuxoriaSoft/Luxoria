namespace LuxAPI.Models.Messaging
{
    public enum EmailKind { Mention, ResetPassword, VerificationCode, RegistrationInvitation, AccessGranted }

    /// <summary>Generic email job. Args are positional per <see cref="EmailKind"/> (see EmailConsumer).</summary>
    public record EmailMessage(EmailKind Kind, string To, string[] Args);

    /// <summary>Real-time push to a SignalR collection group.</summary>
    public record NotificationMessage(string Event, Guid CollectionId, object?[] Payload);

    public record PhotoUploadedMessage(Guid PhotoId, Guid CollectionId, string ObjectName);

    public record CleanupMessage(DateTime RequestedAt);
}
