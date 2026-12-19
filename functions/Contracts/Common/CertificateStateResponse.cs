using System.Globalization;
using System.Text.Json.Serialization;
using SimpleDiscountVerifier.Api.Domain.Certificates;

namespace SimpleDiscountVerifier.Api.Contracts.Common;

public sealed record CertificateStateResponse(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("nominal")] string Nominal,
    [property: JsonPropertyName("stateVersion")] string StateVersion,
    [property: JsonPropertyName("effectiveAtUtc")] string EffectiveAtUtc,
    [property: JsonPropertyName("state")] string State)
{
    [JsonPropertyName("branchCode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BranchCode { get; init; }

    [JsonPropertyName("branchName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BranchName { get; init; }

    [JsonPropertyName("customerPhone"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerPhone { get; init; }

    [JsonPropertyName("customerName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerName { get; init; }

    [JsonPropertyName("answers"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CertificateAnswerResponse>? Answers { get; init; }

    [JsonPropertyName("waiterCode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WaiterCode { get; init; }

    [JsonPropertyName("waiterName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WaiterName { get; init; }

    [JsonPropertyName("receiptNumber"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptNumber { get; init; }

    public static CertificateStateResponse FromRecordWithAnswers(CertificateHistoryRecord record) =>
        FromRecord(record) with
        {
            Answers = (record.State as CertificateState.WithCustomer)?.Answers?
                .Select(answer => new CertificateAnswerResponse(answer.Code, answer.Value)).ToArray()
        };

    public static CertificateStateResponse FromRecord(CertificateHistoryRecord record)
    {
        var response = new CertificateStateResponse(
            record.Code,
            record.Nominal.ToString("F2", CultureInfo.InvariantCulture),
            record.StateVersion,
            record.EffectiveAtUtc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture),
            record.State.Status.ToString());

        return record.State switch
        {
            CertificateState.AtBranch branch => response with
            {
                BranchCode = branch.BranchCode,
                BranchName = branch.BranchName
            },
            CertificateState.WithCustomer customer => response with
            {
                CustomerPhone = customer.CustomerPhone,
                CustomerName = customer.CustomerName
            },
            CertificateState.WithWaiter waiter => response with
            {
                BranchCode = waiter.BranchCode,
                BranchName = waiter.BranchName,
                WaiterCode = waiter.WaiterCode,
                WaiterName = waiter.WaiterName,
                ReceiptNumber = waiter.ReceiptNumber
            },
            _ => throw new InvalidOperationException("Unknown certificate state.")
        };
    }
}

public sealed record CertificateAnswerResponse(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("value")] string Value);
