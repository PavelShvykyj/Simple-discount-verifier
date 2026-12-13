using Azure;
using Microsoft.Extensions.Logging;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Infrastructure.Storage;

namespace SimpleDiscountVerifier.Api.Application.Certificates;

public sealed record CertificateReturnItem(
    string Code, string ExpectedStateVersion, string BranchCode, string BranchName);

public sealed record CertificateReturnResult(string Code, string? FailureReason);

public sealed class CertificateReturnService(
    CertificateTransitionService transitions,
    ILogger<CertificateReturnService> logger)
{
    public async Task<IReadOnlyList<CertificateReturnResult>> ReturnAsync(
        IReadOnlyList<CertificateReturnItem> items,
        CancellationToken cancellationToken)
    {
        var results = new List<CertificateReturnResult>(items.Count);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var result = await transitions.ApplyAsync(
                    item.Code,
                    item.ExpectedStateVersion,
                    new CertificateState.AtBranch(item.BranchCode, item.BranchName),
                    cancellationToken);
                results.Add(new CertificateReturnResult(item.Code, result.Error?.Code));
            }
            catch (Exception exception) when (
                !cancellationToken.IsCancellationRequested
                && (exception is RequestFailedException || CertificateStorageFailure.IsTemporary(exception)))
            {
                logger.LogWarning("Certificate storage could not confirm a POS return. Azure status: {StorageStatus}.",
                    (exception as RequestFailedException)?.Status);
                results.Add(new CertificateReturnResult(item.Code, "storage_unavailable"));
            }
        }

        return results;
    }
}
