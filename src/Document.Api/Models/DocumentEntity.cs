namespace Document.Api.Models;

public sealed class DocumentEntity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string CreatedBy { get; set; } = string.Empty;
    public string Approver { get; set; } = string.Empty;
    public string Status { get; set; } = "Draft"; // Draft, Submitted, Approved, Rejected
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<ApprovalHistoryEntity> History { get; } = [];
}

public sealed record ApprovalHistoryEntity(
    Guid Id,
    string Action,
    string FromStatus,
    string ToStatus,
    string PerformedBy,
    string? Comment,
    DateTimeOffset Timestamp
);