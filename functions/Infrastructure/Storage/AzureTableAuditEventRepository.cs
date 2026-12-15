using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using SimpleDiscountVerifier.Api.Application.Audit;
using SimpleDiscountVerifier.Api.Application.Common;

namespace SimpleDiscountVerifier.Api.Infrastructure.Storage;

public sealed class AzureTableAuditEventRepository : IAuditEventRepository
{
    private readonly Lazy<TableClient> _client;

    private TableClient Table => _client.Value;

    public AzureTableAuditEventRepository(TableClientProvider tableClientProvider)
    {
        _client = new Lazy<TableClient>(tableClientProvider.CreateAuditEventsClient);
    }

    public async Task<StorageWriteResult> InsertAsync(
        AuditEventRecord auditEvent,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < StorageConstants.AuditInsertMaxAttempts; attempt++)
        {
            try
            {
                await Table.AddEntityAsync(ToEntity(auditEvent), cancellationToken);
                return StorageWriteResult.Created;
            }
            catch (RequestFailedException exception) when (TableStorageWriteResultMapper.IsConflict(exception))
            {
                if (attempt == StorageConstants.AuditInsertMaxAttempts - 1)
                {
                    return StorageWriteResult.Conflict;
                }
            }
        }

        return StorageWriteResult.Conflict;
    }

    public async Task<PagedResult<AuditEventRecord>> ListByCorrelationIdAsync(
        string correlationId,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken)
    {
        var query = Table
            .QueryAsync<TableEntity>(
                entity => entity.PartitionKey == correlationId,
                maxPerPage: pageSize,
                cancellationToken: cancellationToken)
            .AsPages(continuationToken, pageSize);

        await foreach (var page in query.WithCancellation(cancellationToken))
        {
            return new PagedResult<AuditEventRecord>(
                page.Values.Select(ToRecord).ToArray(),
                page.ContinuationToken);
        }

        return new PagedResult<AuditEventRecord>([], null);
    }

    public async Task<PagedResult<AuditEventRecord>> ListAsync(
        string? correlationId,
        string? phoneHash,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken)
    {
        var hasCorrelationId = !string.IsNullOrWhiteSpace(correlationId);
        var hasPhoneHash = !string.IsNullOrWhiteSpace(phoneHash);
        var filter = (hasCorrelationId, hasPhoneHash) switch
        {
            (true, true) => TableClient.CreateQueryFilter(
                $"PartitionKey eq {correlationId} and PhoneHash eq {phoneHash}"),
            (true, false) => TableClient.CreateQueryFilter($"PartitionKey eq {correlationId}"),
            (false, true) => TableClient.CreateQueryFilter($"PhoneHash eq {phoneHash}"),
            _ => null
        };

        var query = Table
            .QueryAsync<TableEntity>(
                filter,
                maxPerPage: pageSize,
                cancellationToken: cancellationToken)
            .AsPages(continuationToken, pageSize);

        await foreach (var page in query.WithCancellation(cancellationToken))
        {
            return new PagedResult<AuditEventRecord>(
                page.Values.Select(ToRecord).ToArray(),
                page.ContinuationToken);
        }

        return new PagedResult<AuditEventRecord>([], null);
    }

    public async Task<PagedResult<AuditEventRecord>> ListOccurredBeforeAsync(
        DateTimeOffset occurredBeforeUtc,
        int pageSize,
        string? continuationToken,
        CancellationToken cancellationToken)
    {
        var filter = TableClient.CreateQueryFilter($"OccurredAtUtc lt {occurredBeforeUtc}");
        var query = Table
            .QueryAsync<TableEntity>(
                filter,
                maxPerPage: pageSize,
                cancellationToken: cancellationToken)
            .AsPages(continuationToken, pageSize);

        await foreach (var page in query.WithCancellation(cancellationToken))
        {
            return new PagedResult<AuditEventRecord>(
                page.Values.Select(ToRecord).ToArray(),
                page.ContinuationToken);
        }

        return new PagedResult<AuditEventRecord>([], null);
    }

    public async Task<StorageWriteResult> DeleteAsync(
        string correlationId,
        string id,
        CancellationToken cancellationToken)
    {
        try
        {
            await Table.DeleteEntityAsync(
                correlationId,
                id,
                ETag.All,
                cancellationToken);

            return StorageWriteResult.Updated;
        }
        catch (RequestFailedException exception) when (TableStorageWriteResultMapper.IsNotFound(exception))
        {
            return StorageWriteResult.NotFound;
        }
    }

    private static TableEntity ToEntity(AuditEventRecord auditEvent)
    {
        var entity = new TableEntity(auditEvent.CorrelationId, auditEvent.Id ?? BuildRowKey(auditEvent.OccurredAtUtc))
        {
            [StorageConstants.Properties.EventType] = auditEvent.EventType,
            [StorageConstants.Properties.ActorType] = auditEvent.ActorType,
            [StorageConstants.Properties.OccurredAtUtc] = auditEvent.OccurredAtUtc,
            [StorageConstants.Properties.MetadataJson] = JsonSerializer.Serialize(auditEvent.Metadata, StorageJson.Options)
        };

        TableStorageMapper.AddIfNotNull(entity, StorageConstants.Properties.PhoneHash, auditEvent.PhoneHash);
        TableStorageMapper.AddIfNotNull(entity, StorageConstants.Properties.ActorId, auditEvent.ActorId);

        return entity;
    }

    private static AuditEventRecord ToRecord(TableEntity entity)
    {
        var metadataJson = TableStorageMapper.GetRequiredString(entity, StorageConstants.Properties.MetadataJson);
        var metadata = JsonSerializer.Deserialize<Dictionary<string, string?>>(
            metadataJson,
            StorageJson.Options) ?? new Dictionary<string, string?>();

        return new AuditEventRecord(
            entity.PartitionKey,
            TableStorageMapper.GetRequiredString(entity, StorageConstants.Properties.EventType),
            TableStorageMapper.GetRequiredDateTimeOffset(entity, StorageConstants.Properties.OccurredAtUtc),
            TableStorageMapper.GetRequiredString(entity, StorageConstants.Properties.ActorType),
            TableStorageMapper.GetOptionalString(entity, StorageConstants.Properties.ActorId),
            TableStorageMapper.GetOptionalString(entity, StorageConstants.Properties.PhoneHash),
            metadata,
            entity.RowKey);
    }

    private static string BuildRowKey(DateTimeOffset occurredAtUtc)
    {
        var suffix = RandomNumberGenerator
            .GetInt32(AuditRowKeyRandomSuffixUpperBound)
            .ToString($"D{StorageConstants.AuditRowKeyRandomSuffixLength}");

        return $"{occurredAtUtc.UtcDateTime:yyyyMMddTHHmmssfffZ}_ae_{suffix}";
    }

    private static int AuditRowKeyRandomSuffixUpperBound =>
        (int)Math.Pow(10, StorageConstants.AuditRowKeyRandomSuffixLength);
}
