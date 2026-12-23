using System.Runtime.CompilerServices;
using System.Text.Json;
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

    private readonly Lazy<TableClient> _client = new(tableClientProvider.CreateCertificateHistoryClient);

    private TableClient Table => _client.Value;

    public Task<CertificateHistoryRecord?> GetCurrentAsync(string code, CancellationToken cancellationToken) =>
        GetFirstAsync(TableClient.CreateQueryFilter($"PartitionKey eq {code}"), cancellationToken);

    public async Task<IReadOnlyList<CertificateHistoryRecord>> ListWithWaiterAsync(
        string branchCode, CancellationToken cancellationToken)
    {
        var records = new List<CertificateHistoryRecord>();
        string? previousCode = null;
        var hasMore = false;
        do
        {
            // Start with the next partition so a transition before a row-level cursor stays visible.
            var filter = previousCode is null
                ? string.Empty
                : TableClient.CreateQueryFilter($"PartitionKey gt {previousCode}");
            var pages = Table.QueryAsync<TableEntity>(filter,
                select: ["PartitionKey", "RowKey", State, BranchCode, BranchName, WaiterCode,
                    WaiterName, ReceiptNumber, NominalMinorUnits, EffectiveAtUtcTicks],
                cancellationToken: cancellationToken).AsPages();
            hasMore = false;
            await foreach (var page in pages)
            {
                if (page.Values.Count == 0)
                {
                    if (page.ContinuationToken is not null)
                    {
                        throw new RequestFailedException(503, "Certificate history scan could not advance by partition.");
                    }

                    break;
                }

                // Azure orders each partition by RowKey, with the current state first.
                foreach (var entity in page.Values)
                {
                    if (entity.PartitionKey == previousCode)
                    {
                        continue;
                    }

                    previousCode = entity.PartitionKey;
                    if (entity.GetString(State) == nameof(CertificateStatus.WithWaiter)
                        && entity.GetString(BranchCode) == branchCode)
                    {
                        records.Add(ToRecord(entity));
                    }
                }

                hasMore = page.ContinuationToken is not null;
                break;
            }
        }
        while (hasMore);

        return records;
    }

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
        var pages = Table.QueryAsync<TableEntity>(filter, pageSize, cancellationToken: cancellationToken)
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
            await Table.AddEntityAsync(ToEntity(record), cancellationToken);
            return StorageWriteResult.Created;
        }
        catch (RequestFailedException exception) when (
            TableStorageWriteResultMapper.IsConflict(exception)
            && exception.ErrorCode == TableErrorCode.EntityAlreadyExists.ToString())
        {
            return StorageWriteResult.Conflict;
        }
    }

    public async IAsyncEnumerable<string> ListExpiredCodesAsync(
        DateTimeOffset cutoffUtc,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = TableClient.CreateQueryFilter($"EffectiveAtUtcTicks lt {cutoffUtc.UtcTicks}");
        string? previousCode = null;

        await foreach (var entity in Table.QueryAsync<TableEntity>(
                           filter, select: ["PartitionKey"], cancellationToken: cancellationToken))
        {
            if (entity.PartitionKey != previousCode)
            {
                previousCode = entity.PartitionKey;
                yield return previousCode;
            }
        }
    }

    public async Task DeleteExpiredHistoryAsync(
        string code,
        DateTimeOffset cutoffUtc,
        CancellationToken cancellationToken)
    {
        var partitionFilter = TableClient.CreateQueryFilter($"PartitionKey eq {code}");
        string? currentKey = null;
        await foreach (var entity in Table.QueryAsync<TableEntity>(
                           partitionFilter, maxPerPage: 1, select: ["RowKey"], cancellationToken: cancellationToken))
        {
            currentKey = entity.RowKey;
            break;
        }

        if (currentKey is null)
        {
            throw new InvalidOperationException("The certificate has no current history row.");
        }

        // New transitions receive smaller keys, so they cannot enter the delete range.
        var expiredFilter = TableClient.CreateQueryFilter(
            $"PartitionKey eq {code} and RowKey gt {currentKey} and EffectiveAtUtcTicks lt {cutoffUtc.UtcTicks}");
        await foreach (var entity in Table.QueryAsync<TableEntity>(
                           expiredFilter, select: ["RowKey"], cancellationToken: cancellationToken))
        {
            var response = await Table.DeleteEntityAsync(code, entity.RowKey, cancellationToken: cancellationToken);
            if (response.Status == 404)
            {
                var exception = new RequestFailedException(response);
                if (exception.ErrorCode != TableErrorCode.EntityNotFound.ToString()
                    && exception.ErrorCode != TableErrorCode.ResourceNotFound.ToString())
                {
                    throw exception;
                }
            }
        }
    }

    private async Task<CertificateHistoryRecord?> GetFirstAsync(string filter, CancellationToken cancellationToken)
    {
        await foreach (var entity in Table.QueryAsync<TableEntity>(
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
                if (withCustomer.Answers is { } answers)
                {
                    entity[StorageConstants.Properties.AnswersJson] = JsonSerializer.Serialize(answers, StorageJson.Options);
                }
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
                TableStorageMapper.GetRequiredString(entity, CustomerName),
                TableStorageMapper.GetOptionalString(entity, StorageConstants.Properties.AnswersJson) is { } answersJson
                    ? JsonSerializer.Deserialize<CertificateAnswer[]>(answersJson, StorageJson.Options)
                    : null),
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
