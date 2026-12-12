using System.Globalization;
using System.Net;
using System.Text.Json;
using Azure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using SimpleDiscountVerifier.Api.Application.Certificates;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Contracts.Admin;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Functions.Http;

namespace SimpleDiscountVerifier.Api.Functions.Admin;

public sealed class AdminCertificatesFunction(
    CertificateTransitionService transitions,
    ICertificateHistoryRepository history,
    ILogger<AdminCertificatesFunction> logger)
{
    private const int PageSize = 50;
    private const int MaxTableStringLength = 64 * 1024 / sizeof(char);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ApplicationError InvalidCursor = new(
        "invalid_cursor", "The cursor is invalid for this history request.", HttpStatusCode.BadRequest);

    [Function(nameof(IssueCertificate))]
    public async Task<HttpResponseData> IssueCertificate(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = AdminApiRoutes.BackofficeCertificateIssue)]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        CertificateIssueRequest? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<CertificateIssueRequest>(
                request.Body, JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return await WriteInvalidRequestAsync(request, "Request body must be valid JSON.", cancellationToken);
        }

        if (body is null || !CertificateCode.IsValid(body.Code)
            || body.ExpectedStateVersion is not { Length: 19 } version
            || version.AsSpan().ContainsAnyExceptInRange('0', '9')
            || string.IsNullOrWhiteSpace(body.CustomerPhone)
            || string.IsNullOrWhiteSpace(body.CustomerName))
        {
            return await WriteInvalidRequestAsync(
                request, "A valid code, expectedStateVersion, customerPhone and customerName are required.",
                cancellationToken);
        }

        if (body.CustomerPhone.Length > MaxTableStringLength || body.CustomerName.Length > MaxTableStringLength)
        {
            return await WriteInvalidRequestAsync(
                request, "customerPhone and customerName must each fit within 64 KiB in UTF-16.",
                cancellationToken);
        }

        try
        {
            var result = await transitions.ApplyAsync(
                body.Code, version, new CertificateState.WithCustomer(body.CustomerPhone, body.CustomerName),
                cancellationToken);

            return result.IsSuccess
                ? await HttpResponseWriter.WriteJsonAsync(
                    request, HttpStatusCode.OK, CertificateStateResponse.FromRecord(result.Value!), cancellationToken)
                : await WriteErrorAsync(request, result.Error!, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && IsTemporaryStorageFailure(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

    [Function(nameof(GetCertificateHistory))]
    public async Task<HttpResponseData> GetCertificateHistory(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = AdminApiRoutes.BackofficeCertificateHistory)]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var query = QueryHelpers.ParseQuery(request.Url.Query);
        if (!query.TryGetValue("code", out var codes) || codes.Count != 1 || !CertificateCode.IsValid(codes[0]))
        {
            return await WriteInvalidRequestAsync(request, "A valid code is required.", cancellationToken);
        }

        var code = codes[0]!;
        DateTimeOffset? atUtc = null;
        if (query.TryGetValue("atUtc", out var dates))
        {
            if (dates.Count != 1 || !TryParseUtc(dates[0], out var parsedAtUtc))
            {
                return await WriteInvalidRequestAsync(
                    request, "atUtc must be an ISO 8601 timestamp ending in Z.", cancellationToken);
            }

            atUtc = parsedAtUtc;
        }

        string? continuationToken = null;
        if (query.TryGetValue("cursor", out var cursors)
            && (cursors.Count != 1 || cursors[0] is not { Length: > 0 } cursor
                || !CertificateHistoryCursor.TryDecode(cursor, code, atUtc, out continuationToken)))
        {
            return await WriteErrorAsync(request, InvalidCursor, cancellationToken);
        }

        try
        {
            var current = await history.GetCurrentAsync(code, cancellationToken);
            if (current is null)
            {
                return await WriteErrorAsync(request,
                    new ApplicationError("certificate_not_found", "The certificate was not found.", HttpStatusCode.NotFound),
                    cancellationToken);
            }

            PagedResult<CertificateHistoryRecord> page;
            try
            {
                page = await history.GetPageAsync(code, PageSize, continuationToken, cancellationToken);
            }
            catch (RequestFailedException exception) when (
                continuationToken is not null && exception.Status == (int)HttpStatusCode.BadRequest)
            {
                return await WriteErrorAsync(request, InvalidCursor, cancellationToken);
            }

            JsonElement? stateAtUtc = null;
            if (atUtc is { } date)
            {
                var recordAtUtc = await history.GetAtAsync(code, date, cancellationToken);
                stateAtUtc = JsonSerializer.SerializeToElement(
                    recordAtUtc is null ? null : CertificateStateResponse.FromRecord(recordAtUtc), JsonOptions);
            }

            var response = new CertificateHistoryResponse(
                CertificateStateResponse.FromRecord(current),
                page.Items.Select(CertificateStateResponse.FromRecord).ToArray(),
                page.ContinuationToken is { } next ? CertificateHistoryCursor.Encode(code, atUtc, next) : null,
                stateAtUtc);
            return await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK, response, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && IsTemporaryStorageFailure(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

    private static bool TryParseUtc(string? value, out DateTimeOffset result)
    {
        const string secondsFormat = "yyyy-MM-dd'T'HH:mm:ss";
        result = default;
        var format = value?.Length switch
        {
            20 => secondsFormat + "'Z'",
            >= 22 and <= 28 => secondsFormat + "." + new string('f', value.Length - 21) + "'Z'",
            _ => null
        };

        return format is not null && DateTimeOffset.TryParseExact(
            value, format, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out result);
    }

    private static bool IsTemporaryStorageFailure(Exception exception) => exception switch
    {
        RequestFailedException failure => failure.Status is 0 or 408 or 429 or >= 500 and <= 599,
        OperationCanceledException or TimeoutException => true,
        AggregateException { InnerExceptions.Count: > 0 } retries =>
            retries.InnerExceptions.All(IsTemporaryStorageFailure),
        _ => false
    };

    private Task<HttpResponseData> WriteStorageUnavailableAsync(
        HttpRequestData request, CancellationToken cancellationToken)
    {
        logger.LogWarning("Certificate storage is temporarily unavailable.");
        return WriteErrorAsync(request,
            new ApplicationError("storage_unavailable", "Certificate storage is temporarily unavailable.",
                HttpStatusCode.ServiceUnavailable),
            cancellationToken);
    }

    private static Task<HttpResponseData> WriteInvalidRequestAsync(
        HttpRequestData request, string message, CancellationToken cancellationToken) =>
        WriteErrorAsync(request,
            new ApplicationError("invalid_request", message, HttpStatusCode.BadRequest), cancellationToken);

    private static Task<HttpResponseData> WriteErrorAsync(
        HttpRequestData request, ApplicationError error, CancellationToken cancellationToken) =>
        HttpResponseWriter.WriteJsonAsync(request, error.StatusCode,
            new { error = new { code = error.Code, message = error.Message } }, cancellationToken);
}
