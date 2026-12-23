using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleDiscountVerifier.Api.Contracts.Common;

namespace SimpleDiscountVerifier.Api.Contracts.Pos;

public sealed record PosCertificateStateRequest(string? Code);

public sealed record PosCertificatesWithWaiterRequest(string? BranchCode);

public sealed record PosCertificatesWithWaiterResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<CertificateStateResponse> Items);

public sealed record PosCertificateRedeemRequest(
    string? Code,
    string? ExpectedStateVersion,
    string? BranchCode,
    string? BranchName,
    string? WaiterCode,
    string? WaiterName)
{
    public string? ReceiptNumber
    {
        get;
        init => field = value ?? throw new JsonException("Receipt number must be a string when supplied.");
    }
}

public sealed record PosCertificateReturnRequest(IReadOnlyList<PosCertificateReturnItem?>? Items);

public sealed record PosCertificateReturnItem(
    string? Code, string? ExpectedStateVersion, string? BranchCode, string? BranchName);

public sealed record PosCertificateReturnResponse(
    [property: JsonPropertyName("results")] IReadOnlyList<PosCertificateReturnResult> Results);

public sealed record PosCertificateReturnResult(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("reason"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason);

public sealed record PosCertificateHistoryRequest(string? FromUtc, string? ToUtc, JsonElement Cursor);

public sealed record PosCertificateHistoryResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<CertificateStateResponse> Items,
    [property: JsonPropertyName("nextCursor"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? NextCursor);
