using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Domain.Certificates;

namespace SimpleDiscountVerifier.Api.Application.Certificates;

public interface ICertificateHistoryRepository
{
    Task<CertificateHistoryRecord?> GetCurrentAsync(string code, CancellationToken cancellationToken);
    Task<IReadOnlyList<CertificateHistoryRecord>> ListWithWaiterAsync(
        string branchCode, CancellationToken cancellationToken);

    Task<CertificateHistoryRecord?> GetAtAsync(
        string code,
        DateTimeOffset atUtc,
        CancellationToken cancellationToken);

    Task<PagedResult<CertificateHistoryRecord>> GetPageAsync(
        string code,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken);

    Task<PagedResult<CertificateHistoryRecord>> GetPeriodPageAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken);

    Task<StorageWriteResult> InsertAsync(CertificateHistoryRecord record, CancellationToken cancellationToken);

    IAsyncEnumerable<string> ListExpiredCodesAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken);

    Task DeleteExpiredHistoryAsync(string code, DateTimeOffset cutoffUtc, CancellationToken cancellationToken);
}
