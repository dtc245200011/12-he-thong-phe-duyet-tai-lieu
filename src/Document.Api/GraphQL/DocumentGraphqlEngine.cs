using System.Text.RegularExpressions;
using Document.Api.Models;

namespace Document.Api.GraphQL;

// Hợp đồng Request / Response cho endpoint POST /graphql
public sealed record GraphqlRequest(string? Query);

public sealed record GraphqlResponse(
    Dictionary<string, object?>? Data,
    IReadOnlyList<string>? Errors)
{
    public bool HasErrors => Errors is { Count: > 0 };
}

public static class DocumentGraphqlEngine
{
    // Danh sách các trường hợp lệ mà kiểu Document hỗ trợ truy vấn
    private static readonly HashSet<string> SupportedFields = new(StringComparer.Ordinal)
    {
        "id",
        "title",
        "content",
        "createdBy",
        "approver",
        "status",
        "createdAt",
        "updatedAt",
        "historyCount"
    };

    // Regex tối giản khớp dạng: { documents { id title status } } hoặc query { documents { ... } }
    private static readonly Regex DocumentsQueryRegex = new(
        @"^\s*(?:query\s*)?\{\s*documents\s*\{(?<fields>[^\}]+)\}\s*\}\s*$",
        RegexOptions.Compiled | RegexOptions.Singleline
    );

    // 1. Trích xuất danh sách tên trường từ chuỗi truy vấn
    public static List<string>? ParseDocumentFields(string query)
    {
        var compact = Regex.Replace(query.Trim(), @"\s+", " ");
        var match = DocumentsQueryRegex.Match(compact);
        if (!match.Success)
        {
            return null;
        }

        var fields = match.Groups["fields"].Value
            .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        return fields.Count > 0 ? fields : null;
    }

    // 2. Field selection: chỉ chọn đúng các trường Client yêu cầu (giữ đúng thứ tự)
    public static Dictionary<string, object?> ShapeDocument(DocumentEntity doc, IReadOnlyList<string> selectedFields)
    {
        var shaped = new Dictionary<string, object?>();

        foreach (var field in selectedFields)
        {
            if (shaped.ContainsKey(field)) continue;

            shaped[field] = field switch
            {
                "id" => doc.Id,
                "title" => doc.Title,
                "content" => doc.Content,
                "createdBy" => doc.CreatedBy,
                "approver" => doc.Approver,
                "status" => doc.Status,
                "createdAt" => doc.CreatedAt,
                "updatedAt" => doc.UpdatedAt,
                "historyCount" => doc.History.Count,
                _ => null
            };
        }

        return shaped;
    }

    // 3. Thực thi truy vấn và trả về cấu trúc { data, errors }
    public static GraphqlResponse ExecuteQuery(string? query, IReadOnlyList<DocumentEntity> documents)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new GraphqlResponse(null, ["Truy van GraphQL khong duoc de trong."]);
        }

        var selectedFields = ParseDocumentFields(query);
        if (selectedFields is null)
        {
            return new GraphqlResponse(
                null,
                ["Cu phap truy van khong hop le. Mau dung: { documents { id title status } }"]);
        }

        var invalidFields = selectedFields
            .Where(f => !SupportedFields.Contains(f))
            .Distinct()
            .ToList();

        if (invalidFields.Count > 0)
        {
            var errors = invalidFields
                .Select(f => $"Truong '{f}' khong ton tai tren kieu 'Document'. Cac truong hop le: {string.Join(", ", SupportedFields)}.")
                .ToList();

            return new GraphqlResponse(null, errors);
        }

        var shapedDocuments = documents
            .Select(doc => ShapeDocument(doc, selectedFields))
            .ToList();

        var data = new Dictionary<string, object?>
        {
            ["documents"] = shapedDocuments
        };

        return new GraphqlResponse(data, null);
    }
}