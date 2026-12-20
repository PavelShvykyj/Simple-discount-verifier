using SimpleDiscountVerifier.Api.Contracts.Common;

namespace SimpleDiscountVerifier.Api.Contracts.System;

public sealed record CleanupResponse(
    DateTimeOffset RanAt,
    CleanupTableResponse DiscountRuntime,
    CleanupTableResponse AuditEvents);

public sealed record CleanupTableResponse(
    DateTimeOffset CutoffUtc,
    int Scanned,
    int Deleted,
    int Skipped,
    int Failed);

public sealed record ScheduledCleanupResponse(
    DateTimeOffset RanAt,
    CleanupStepResponse<CleanupTableResponse> DiscountRuntime,
    CleanupStepResponse<CleanupTableResponse> AuditEvents,
    CleanupStepResponse<CertificateHistoryCleanupResponse> CertificateHistory);

public sealed record CleanupStepResponse<T>(T? Result, ApiError? Error) where T : class;

public sealed record CertificateHistoryCleanupResponse(
    DateTimeOffset CutoffUtc,
    IReadOnlyList<CertificateCleanupItemResponse> Results);

public sealed record CertificateCleanupItemResponse(string Code, string Status);
