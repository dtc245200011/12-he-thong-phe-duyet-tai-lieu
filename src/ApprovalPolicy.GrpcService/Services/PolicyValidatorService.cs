using ApprovalPolicy.Grpc;
using Grpc.Core;

namespace ApprovalPolicy.GrpcService.Services;

public sealed class PolicyValidatorService : PolicyValidator.PolicyValidatorBase
{
    private readonly ILogger<PolicyValidatorService> _logger;

    public PolicyValidatorService(ILogger<PolicyValidatorService> logger)
    {
        _logger = logger;
    }

    public override Task<ValidateDocumentReply> ValidateForSubmission(
        ValidateDocumentRequest request,
        ServerCallContext context)
    {
        _logger.LogInformation(
            "Dang kiem tra chinh sach gRPC cho tai lieu {DocumentId} (Tieu de: {Title})",
            request.DocumentId, request.Title);

        // Quy tắc 1: Tiêu đề không được quá ngắn
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length < 3)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Tieu de tai lieu phai co it nhat 3 ky tu truoc khi gui phe duyet."));
        }

        // Quy tắc 2: Nội dung tài liệu phải có tối thiểu 5 ký tự
        if (string.IsNullOrWhiteSpace(request.Content) || request.Content.Trim().Length < 5)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Noi dung tai lieu qua ngan (can it nhat 5 ky tu) de gui phe duyet."));
        }

        // Quy tắc 3: Không được để trống người tạo hoặc người phê duyệt
        if (string.IsNullOrWhiteSpace(request.CreatedBy) || string.IsNullOrWhiteSpace(request.Approver))
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Thieu thong tin nguoi tao hoac nguoi phe duyet."));
        }

        return Task.FromResult(new ValidateDocumentReply
        {
            IsValid = true,
            Message = "Tai lieu dat day du chinh sach phe duyet.",
            CheckedAt = DateTimeOffset.UtcNow.ToString("O")
        });
    }
}