using Microsoft.Extensions.Logging;
using SimpleDiscountVerifier.Api.Application.Certificates;

namespace SimpleDiscountVerifier.Api.Application.System;

public sealed class CertificateHistoryCleanupService(
    ICertificateHistoryRepository repository,
    ILogger<CertificateHistoryCleanupService> logger)
{
    public async Task<CertificateHistoryCleanupResult> RunAsync(
        DateTimeOffset cutoffUtc,
        CancellationToken cancellationToken)
    {
        // Finish discovering codes before deleting rows that the discovery query pages through.
        var codes = new List<string>();
        var discoveryComplete = true;
        try
        {
            await foreach (var code in repository.ListExpiredCodesAsync(cutoffUtc, cancellationToken))
            {
                codes.Add(code);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Certificate discovery stopped after finding {Found} codes ({ExceptionType}).",
                codes.Count, exception.GetType().Name);
            discoveryComplete = false;
        }

        var results = new List<CertificateCleanupItem>(codes.Count);
        foreach (var code in codes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await repository.DeleteExpiredHistoryAsync(code, cutoffUtc, cancellationToken);
                results.Add(new CertificateCleanupItem(code, IsSuccess: true));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Certificate cleanup failed ({ExceptionType}).", exception.GetType().Name);
                results.Add(new CertificateCleanupItem(code, IsSuccess: false));
            }
        }

        logger.LogInformation(
            "Certificate history cleanup processed {Processed} codes, with {Failed} failures. Discovery complete {DiscoveryComplete}.",
            results.Count,
            results.Count(item => !item.IsSuccess),
            discoveryComplete);

        return new CertificateHistoryCleanupResult(cutoffUtc, results, discoveryComplete);
    }
}
