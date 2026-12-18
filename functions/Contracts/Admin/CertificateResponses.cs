using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleDiscountVerifier.Api.Contracts.Common;

namespace SimpleDiscountVerifier.Api.Contracts.Admin;

public sealed record CertificateHistoryResponse(
    [property: JsonPropertyName("current")] CertificateStateResponse Current,
    [property: JsonPropertyName("items")] IReadOnlyList<CertificateStateResponse> Items,
    [property: JsonPropertyName("nextCursor")] string? NextCursor,
    [property: JsonPropertyName("allowedTransitions")] IReadOnlyDictionary<string, string[]>? AllowedTransitions,
    [property: JsonPropertyName("stateAtUtc"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    JsonElement? StateAtUtc);
