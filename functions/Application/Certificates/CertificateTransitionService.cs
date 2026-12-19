using System.Net;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Domain.Shared;

namespace SimpleDiscountVerifier.Api.Application.Certificates;

public sealed class CertificateTransitionService(
    ICertificateHistoryRepository repository,
    CertificateTransitionPolicy policy,
    IClock clock)
{
    public async Task<ApplicationResult<CertificateHistoryRecord>> ApplyAsync(
        string code,
        string expectedStateVersion,
        CertificateState targetState,
        CancellationToken cancellationToken)
    {
        var current = await repository.GetCurrentAsync(code, cancellationToken);
        if (current is null)
        {
            return Failure("certificate_not_found", "The certificate was not found.", HttpStatusCode.NotFound);
        }

        var nextVersion = CertificateStateVersion.TryGetNext(expectedStateVersion);
        if (IsReplay(current, nextVersion, targetState))
        {
            return ApplicationResult<CertificateHistoryRecord>.Success(current);
        }

        if (nextVersion is null || current.StateVersion != expectedStateVersion)
        {
            return VersionConflict();
        }

        var decision = policy.Check(current.State.Status, targetState.Status);
        if (decision == CertificateTransitionDecision.InvalidConfiguration)
        {
            return Failure(
                "invalid_configuration", "CertificateAllowedTransitions is invalid or missing.",
                HttpStatusCode.InternalServerError);
        }

        if (decision == CertificateTransitionDecision.Disallowed)
        {
            return Failure("invalid_transition", "The certificate transition is not allowed.", HttpStatusCode.Conflict);
        }

        var effectiveAt = clock.UtcNow;
        var next = current with
        {
            StateVersion = nextVersion,
            EffectiveAtUtc = effectiveAt > current.EffectiveAtUtc ? effectiveAt : current.EffectiveAtUtc.AddTicks(1),
            State = targetState
        };

        var write = await repository.InsertAsync(next, cancellationToken);
        if (write.Status == StorageWriteStatus.Created)
        {
            return ApplicationResult<CertificateHistoryRecord>.Success(next);
        }

        if (write.Status != StorageWriteStatus.Conflict)
        {
            throw new InvalidOperationException($"Unexpected certificate history insert status '{write.Status}'.");
        }

        var latest = await repository.GetCurrentAsync(code, cancellationToken);
        return latest is not null && IsReplay(latest, nextVersion, targetState)
            ? ApplicationResult<CertificateHistoryRecord>.Success(latest)
            : VersionConflict();
    }

    private static bool IsReplay(CertificateHistoryRecord record, string? nextVersion, CertificateState targetState)
    {
        if (record.StateVersion != nextVersion)
        {
            return false;
        }

        if (record.State is CertificateState.WithCustomer current && targetState is CertificateState.WithCustomer target)
        {
            return current.CustomerPhone == target.CustomerPhone
                && current.CustomerName == target.CustomerName
                && AnswersMatch(current.Answers, target.Answers);
        }

        return record.State == targetState;
    }

    private static bool AnswersMatch(IReadOnlyList<CertificateAnswer>? current, IReadOnlyList<CertificateAnswer>? target)
    {
        if (current is null || target is null)
        {
            return current is null && target is null;
        }

        return current.OrderBy(answer => answer.Code, StringComparer.Ordinal)
            .SequenceEqual(target.OrderBy(answer => answer.Code, StringComparer.Ordinal));
    }

    private static ApplicationResult<CertificateHistoryRecord> VersionConflict() =>
        Failure("state_version_conflict", "The expected certificate state version does not match.", HttpStatusCode.Conflict);

    private static ApplicationResult<CertificateHistoryRecord> Failure(string code, string message, HttpStatusCode status) =>
        ApplicationResult<CertificateHistoryRecord>.Failure(new ApplicationError(code, message, status));
}
