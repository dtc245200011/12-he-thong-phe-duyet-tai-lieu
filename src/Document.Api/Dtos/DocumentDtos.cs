namespace Document.Api.Dtos;

// Request DTOs
public sealed record CreateDocumentRequest(
    string Title,
    string Content,
    string CreatedBy,
    string Approver
);

public sealed record ReviewDocumentRequest(
    string PerformedBy,
    string? Comment
);

// Response DTOs
public sealed record DocumentSummaryDto(
    Guid Id,
    string Title,
    string CreatedBy,
    string Approver,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public sealed record ApprovalHistoryDto(
    string Action,
    string FromStatus,
    string ToStatus,
    string PerformedBy,
    string? Comment,
    DateTimeOffset Timestamp
);

public sealed record DocumentDetailDto(
    Guid Id,
    string Title,
    string Content,
    string CreatedBy,
    string Approver,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    List<ApprovalHistoryDto> History
);

// Error DTO thống nhất cho toàn bộ API
public sealed record ApiError(string Code, string Message);