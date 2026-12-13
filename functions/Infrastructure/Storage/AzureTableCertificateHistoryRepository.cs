using Azure;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using SimpleDiscountVerifier.Api.Application.Certificates;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Domain.Certificates;

namespace SimpleDiscountVerifier.Api.Infrastructure.Storage;

public sealed class AzureTableCertificateHistoryRepository(TableClientProvider tableClientProvider)
    : ICertificateHistoryRepository
{
    private const string EffectiveAtUtcTicks = nameof(EffectiveAtUtcTicks);
    private const string NominalMinorUnits = nameof(NominalMinorUnits);
    private const string State = nameof(State);
    private const string BranchCode = nameof(BranchCode);
    private const string BranchName = nameof(BranchName);
    private const string CustomerPhone = nameof(CustomerPhone);
    private const string CustomerName = nameof(CustomerName);
    private const string WaiterCode = nameof(WaiterCode);
    private const string WaiterName = nameof(WaiterName);
    private const string ReceiptNumber = nameof(ReceiptNumber);
    private const decimal MinorUnitsPerUnit = 100m;

    private readonly TableClient _tableClient = tableClientProvider.CreateCertificateHistoryClient();

    public Task<CertificateHistoryRecord?> GetCurrentAsync(string code, CancellationToken cancellationToken) =>
        GetFirstAsync(TableClient.CreateQueryFilter($"PartitionKey eq {code}"), cancellationToken);

    public Task<CertificateHistoryRecord?> GetAtAsync(
        string code,
        DateTimeOffset atUtc,
        CancellationToken cancellationToken) =>
        GetFirstAsync(
            TableClient.CreateQueryFilter($"PartitionKey eq {code} and EffectiveAtUtcTicks le {atUtc.UtcTicks}"),
            cancellationToken);

    public Task<PagedResult<CertificateHistoryRecord>> GetPageAsync(
        string code,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken) =>
        ReadPageAsync(TableClient.CreateQueryFilter($"PartitionKey eq {code}"),
            pageSize, continuationToken, cancellationToken);

    public Task<PagedResult<CertificateHistoryRecord>> GetPeriodPageAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken) =>
        ReadPageAsync(
            TableClient.CreateQueryFilter($"EffectiveAtUtcTicks ge {fromUtc.UtcTicks} and EffectiveAtUtcTicks lt {toUtc.UtcTicks}"),
            pageSize, continuationToken, cancellationToken);

    private async Task<PagedResult<CertificateHistoryRecord>> ReadPageAsync(
        string filter,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken)
    {
        var pages = _tableClient.QueryAsync<TableEntity>(filter, pageSize, cancellationToken: cancellationToken)
            .AsPages(continuationToken, pageSize);

        await foreach (var page in pages)
        {
            return new PagedResult<CertificateHistoryRecord>(
                page.Values.Select(ToRecord).ToArray(),
                page.ContinuationToken);
        }

        return new PagedResult<CertificateHistoryRecord>([], null);
    }

    public async Task<StorageWriteResult> InsertAsync(CertificateHistoryRecord record, CancellationToken cancellationToken)
    {
        try
        {
            await _tableClient.AddEntityAsync(ToEntity(record), cancellationToken);
            return StorageWriteResult.Created;
        }
        catch (RequestFailedException exception) when (
            TableStorageWriteResultMapper.IsConflict(exception)
            && exception.ErrorCode == TableErrorCode.EntityAlreadyExists.ToString())
        {
            return StorageWriteResult.Conflict;
        }
    }

    private async Task<CertificateHistoryRecord?> GetFirstAsync(string filter, CancellationToken cancellationToken)
    {
        await foreach (var entity in _tableClient.QueryAsync<TableEntity>(
                           filter, maxPerPage: 1, cancellationToken: cancellationToken))
        {
            return ToRecord(entity);
        }

        return null;
    }

    private static TableEntity ToEntity(CertificateHistoryRecord record)
    {
        if (record.Nominal <= 0 || record.Nominal > long.MaxValue / MinorUnitsPerUnit
            || record.Nominal != decimal.Round(record.Nominal, 2))
        {
            throw new InvalidOperationException("Certificate nominal must be a positive Int64 amount in minor units.");
        }

        var entity = new TableEntity(record.Code, record.StateVersion)
        {
            [EffectiveAtUtcTicks] = record.EffectiveAtUtc.UtcTicks,
            [NominalMinorUnits] = (long)(record.Nominal * MinorUnitsPerUnit),
            [State] = record.State.Status.ToString()
        };

        switch (record.State)
        {
            case CertificateState.AtBranch atBranch:
                TableStorageMapper.AddIfNotNull(entity, BranchCode, atBranch.BranchCode);
                TableStorageMapper.AddIfNotNull(entity, BranchName, atBranch.BranchName);
                break;
            case CertificateState.WithCustomer withCustomer:
                entity[CustomerPhone] = withCustomer.CustomerPhone;
                entity[CustomerName] = withCustomer.CustomerName;
                break;
            case CertificateState.WithWaiter withWaiter:
                entity[BranchCode] = withWaiter.BranchCode;
                entity[BranchName] = withWaiter.BranchName;
                entity[WaiterCode] = withWaiter.WaiterCode;
                entity[WaiterName] = withWaiter.WaiterName;
                TableStorageMapper.AddIfNotNull(entity, ReceiptNumber, withWaiter.ReceiptNumber);
                break;
        }

        return entity;
    }

    private static CertificateHistoryRecord ToRecord(TableEntity entity)
    {
        var nominal = TableStorageMapper.GetRequiredInt64(entity, NominalMinorUnits) / MinorUnitsPerUnit;
        var effectiveAt = new DateTimeOffset(TableStorageMapper.GetRequiredInt64(entity, EffectiveAtUtcTicks), TimeSpan.Zero);
        CertificateState state = TableStorageMapper.GetRequiredString(entity, State) switch
        {
            nameof(CertificateStatus.AtBranch) => new CertificateState.AtBranch(
                TableStorageMapper.GetOptionalString(entity, BranchCode),
                TableStorageMapper.GetOptionalString(entity, BranchName)),
            nameof(CertificateStatus.WithCustomer) => new CertificateState.WithCustomer(
                TableStorageMapper.GetRequiredString(entity, CustomerPhone),
                TableStorageMapper.GetRequiredString(entity, CustomerName)),
            nameof(CertificateStatus.WithWaiter) => new CertificateState.WithWaiter(
                TableStorageMapper.GetRequiredString(entity, BranchCode),
                TableStorageMapper.GetRequiredString(entity, BranchName),
                TableStorageMapper.GetRequiredString(entity, WaiterCode),
                TableStorageMapper.GetRequiredString(entity, WaiterName),
                TableStorageMapper.GetOptionalString(entity, ReceiptNumber)),
            _ => throw new InvalidOperationException("Stored certificate status is invalid.")
        };

        return new CertificateHistoryRecord(entity.PartitionKey, nominal, entity.RowKey, effectiveAt, state);
    }
}
