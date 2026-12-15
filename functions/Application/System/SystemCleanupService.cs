using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleDiscountVerifier.Api.Application.Audit;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Application.Redemptions;
using SimpleDiscountVerifier.Api.Domain.Shared;
using SimpleDiscountVerifier.Api.Infrastructure.Options;

namespace SimpleDiscountVerifier.Api.Application.System;

public sealed class SystemCleanupService
{
    private const int CleanupPageSize = 100;
    private const string DiscountRuntimeRetentionHoursSettingName = "DiscountRuntimeRetentionHours";
    private const string AuditEventsRetentionDaysSettingName = "AuditEventsRetentionDays";
    private const string CertificateHistoryRetentionDaysSettingName = "CertificateHistoryRetentionDays";

    private readonly IDiscountRuntimeRepository _runtimeRepository;
    private readonly IAuditEventRepository _auditEventRepository;
    private readonly CertificateHistoryCleanupService _certificateHistoryCleanup;
    private readonly RuntimeOptions _runtimeOptions;
    private readonly IClock _clock;
    private readonly ILogger<SystemCleanupService> _logger;

    public SystemCleanupService(
        IDiscountRuntimeRepository runtimeRepository,
        IAuditEventRepository auditEventRepository,
        CertificateHistoryCleanupService certificateHistoryCleanup,
        IOptions<RuntimeOptions> runtimeOptions,
        IClock clock,
        ILogger<SystemCleanupService> logger)
    {
        _runtimeRepository = runtimeRepository;
        _auditEventRepository = auditEventRepository;
        _certificateHistoryCleanup = certificateHistoryCleanup;
        _runtimeOptions = runtimeOptions.Value;
        _clock = clock;
        _logger = logger;
    }

    public async Task<ApplicationResult<SystemCleanupResult>> RunAsync(CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        if (!TryGetCutoff(
            _runtimeOptions.DiscountRuntimeRetentionHours,
            now, TimeSpan.TicksPerHour, out var runtimeCutoff))
        {
            return ApplicationResult<SystemCleanupResult>.Failure(InvalidConfiguration(DiscountRuntimeRetentionHoursSettingName));
        }

        if (!TryGetCutoff(
            _runtimeOptions.AuditEventsRetentionDays,
            now, TimeSpan.TicksPerDay, out var auditCutoff))
        {
            return ApplicationResult<SystemCleanupResult>.Failure(InvalidConfiguration(AuditEventsRetentionDaysSettingName));
        }

        var runtime = await CleanupRuntimeAsync(runtimeCutoff, allPages: false, cancellationToken);
        var audit = await CleanupAuditEventsAsync(auditCutoff, allPages: false, cancellationToken);

        _logger.LogInformation(
            "System cleanup completed. Runtime deleted {RuntimeDeleted}/{RuntimeScanned}. Audit deleted {AuditDeleted}/{AuditScanned}.",
            runtime.Deleted,
            runtime.Scanned,
            audit.Deleted,
            audit.Scanned);

        return ApplicationResult<SystemCleanupResult>.Success(
            new SystemCleanupResult(now, runtime, audit));
    }

    public async Task<ScheduledCleanupResult> RunScheduledAsync(CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var runtime = RunStepAsync(
            "DiscountRuntime", DiscountRuntimeRetentionHoursSettingName, _runtimeOptions.DiscountRuntimeRetentionHours,
            now, TimeSpan.TicksPerHour, (cutoff, token) => CleanupRuntimeAsync(cutoff, allPages: true, token),
            result => result.Failed != 0, cancellationToken);
        var audit = RunStepAsync(
            "AuditEvents", AuditEventsRetentionDaysSettingName, _runtimeOptions.AuditEventsRetentionDays,
            now, TimeSpan.TicksPerDay, (cutoff, token) => CleanupAuditEventsAsync(cutoff, allPages: true, token),
            result => result.Failed != 0, cancellationToken);
        var certificates = RunStepAsync(
            "CertificateHistory", CertificateHistoryRetentionDaysSettingName, _runtimeOptions.CertificateHistoryRetentionDays,
            now, TimeSpan.TicksPerDay, _certificateHistoryCleanup.RunAsync,
            result => !result.DiscoveryComplete || result.Results.Any(item => !item.IsSuccess), cancellationToken);

        await Task.WhenAll(runtime, audit, certificates);
        return new ScheduledCleanupResult(now, await runtime, await audit, await certificates);
    }

    private async Task<CleanupStepResult<T>> RunStepAsync<T>(
        string table,
        string settingName,
        string retention,
        DateTimeOffset now,
        long ticksPerUnit,
        Func<DateTimeOffset, CancellationToken, Task<T>> run,
        Func<T, bool> hasFailures,
        CancellationToken cancellationToken) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetCutoff(retention, now, ticksPerUnit, out var cutoff))
        {
            _logger.LogWarning("Cleanup for {Table} skipped. Invalid setting {SettingName}.", table, settingName);
            return new CleanupStepResult<T>(null, InvalidConfiguration(settingName));
        }

        try
        {
            var result = await run(cutoff, cancellationToken);
            return new CleanupStepResult<T>(result, hasFailures(result) ? IncompleteCleanup() : null);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Cleanup for {Table} failed ({ExceptionType}).", table, exception.GetType().Name);
            return new CleanupStepResult<T>(null, IncompleteCleanup());
        }
    }

    private async Task<CleanupTableResult> CleanupRuntimeAsync(
        DateTimeOffset cutoffUtc,
        bool allPages,
        CancellationToken cancellationToken)
    {
        string? continuationToken = null;
        var scanned = 0;
        var deleted = 0;
        var skipped = 0;
        var failed = 0;

        do
        {
            var page = await _runtimeRepository.ListUpdatedBeforeAsync(
                cutoffUtc, CleanupPageSize, continuationToken, cancellationToken);
            continuationToken = page.ContinuationToken;
            scanned += page.Items.Count;

            foreach (var item in page.Items)
            {
                if (string.IsNullOrWhiteSpace(item.ConcurrencyToken))
                {
                    skipped++;
                    continue;
                }

                var result = await _runtimeRepository.DeleteCurrentAsync(
                    item.PhoneRuntimeKey, item.ConcurrencyToken, cancellationToken);

                switch (result.Status)
                {
                    case StorageWriteStatus.Updated or StorageWriteStatus.NotFound:
                        deleted++;
                        break;
                    case StorageWriteStatus.PreconditionFailed:
                        skipped++;
                        break;
                    default:
                        failed++;
                        break;
                }
            }
        }
        while (allPages && continuationToken is not null);

        return new CleanupTableResult(cutoffUtc, scanned, deleted, skipped, failed);
    }

    private async Task<CleanupTableResult> CleanupAuditEventsAsync(
        DateTimeOffset cutoffUtc,
        bool allPages,
        CancellationToken cancellationToken)
    {
        string? continuationToken = null;
        var scanned = 0;
        var deleted = 0;
        var skipped = 0;
        var failed = 0;

        do
        {
            var page = await _auditEventRepository.ListOccurredBeforeAsync(
                cutoffUtc, CleanupPageSize, continuationToken, cancellationToken);
            continuationToken = page.ContinuationToken;
            scanned += page.Items.Count;

            foreach (var item in page.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Id))
                {
                    skipped++;
                    continue;
                }

                var result = await _auditEventRepository.DeleteAsync(item.CorrelationId, item.Id, cancellationToken);
                if (result.Status is StorageWriteStatus.Updated or StorageWriteStatus.NotFound)
                {
                    deleted++;
                }
                else
                {
                    failed++;
                }
            }
        }
        while (allPages && continuationToken is not null);

        return new CleanupTableResult(cutoffUtc, scanned, deleted, skipped, failed);
    }

    private static bool TryGetCutoff(
        string retention,
        DateTimeOffset now,
        long ticksPerUnit,
        out DateTimeOffset cutoff)
    {
        cutoff = default;
        if (!int.TryParse(retention, out var value) || value <= 0 || value > now.UtcTicks / ticksPerUnit)
        {
            return false;
        }

        cutoff = now.ToUniversalTime().AddTicks(-value * ticksPerUnit);
        return true;
    }

    public static ApplicationError Unauthorized() =>
        new(
            SystemErrorCodes.Unauthorized,
            "Cleanup automation key is missing or invalid.",
            HttpStatusCode.Unauthorized);

    private static ApplicationError InvalidConfiguration(string settingName) =>
        new(
            SystemErrorCodes.InvalidConfiguration,
            $"Application setting '{settingName}' must be a positive integer within the supported date range.",
            HttpStatusCode.InternalServerError);

    private static ApplicationError IncompleteCleanup() =>
        new(SystemErrorCodes.CleanupIncomplete, "Table cleanup did not complete.", HttpStatusCode.InternalServerError);
}
