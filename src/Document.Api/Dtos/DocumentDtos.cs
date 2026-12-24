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

// Thông điệp đẩy qua SignalR khi trạng thái tài liệu thay đổi
public sealed record DocumentNotificationDto(
    Guid DocumentId,
    string Title,
    string EventType,      // DocumentSubmitted | DocumentApproved | DocumentRejected
    string NewStatus,
    string PerformedBy,
    string Message,
    DateTimeOffset Timestamp
);