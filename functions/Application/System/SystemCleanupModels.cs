using SimpleDiscountVerifier.Api.Application.Common;

namespace SimpleDiscountVerifier.Api.Application.System;

public sealed record SystemCleanupResult(
    DateTimeOffset RanAt,
    CleanupTableResult DiscountRuntime,
    CleanupTableResult AuditEvents);

public sealed record CleanupTableResult(
    DateTimeOffset CutoffUtc,
    int Scanned,
    int Deleted,
    int Skipped,
    int Failed);

public sealed record ScheduledCleanupResult(
    DateTimeOffset RanAt,
    CleanupStepResult<CleanupTableResult> DiscountRuntime,
    CleanupStepResult<CleanupTableResult> AuditEvents,
    CleanupStepResult<CertificateHistoryCleanupResult> CertificateHistory)
{
    public bool IsSuccess => DiscountRuntime.Error is null && AuditEvents.Error is null && CertificateHistory.Error is null;
}

public sealed record CleanupStepResult<T>(T? Result, ApplicationError? Error) where T : class;

public sealed record CertificateHistoryCleanupResult(
    DateTimeOffset CutoffUtc,
    IReadOnlyList<CertificateCleanupItem> Results,
    bool DiscoveryComplete);

public sealed record CertificateCleanupItem(string Code, bool IsSuccess);
