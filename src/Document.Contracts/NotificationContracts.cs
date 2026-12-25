namespace Document.Contracts;

public static class QueueNames
{
    public const string NotificationQueue = "document.notification.queue";
}

public sealed record DocumentNotificationMessage(
    string MessageId,
    Guid DocumentId,
    string Title,
    string EventType,      // DocumentSubmitted | DocumentApproved | DocumentRejected
    string NewStatus,
    string PerformedBy,
    string Recipient,      // Người nhận thông báo (Approver hoặc CreatedBy)
    string Content,
    DateTimeOffset CreatedAt
);