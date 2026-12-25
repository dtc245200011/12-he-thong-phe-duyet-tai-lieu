namespace Document.Contracts;

public static class EventNames
{
    public const string Exchange = "document.events";
}

public static class DocumentRoutingKeys
{
    public const string Created = "document.created";
    public const string Submitted = "document.submitted";
    public const string Approved = "document.approved";
    public const string Rejected = "document.rejected";
}

public sealed record DocumentEvent(
    string EventId,
    string EventType,      // Khớp với routing key: document.submitted, document.approved...
    Guid DocumentId,
    string Title,
    string NewStatus,
    string PerformedBy,
    string Recipient,
    string Message,
    string Version,
    DateTimeOffset Timestamp
);