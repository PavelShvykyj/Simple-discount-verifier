using System.Text.Json;

namespace SimpleDiscountVerifier.Api.Contracts.Admin;

public sealed record CertificateIssueRequest(
    string? Code,
    string? ExpectedStateVersion,
    string? CustomerPhone,
    string? CustomerName,
    JsonElement Answers = default);
