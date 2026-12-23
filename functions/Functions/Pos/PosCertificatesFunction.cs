using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Azure;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using SimpleDiscountVerifier.Api.Application.Certificates;
using SimpleDiscountVerifier.Api.Application.Common;
using SimpleDiscountVerifier.Api.Application.Pos;
using SimpleDiscountVerifier.Api.Contracts.Common;
using SimpleDiscountVerifier.Api.Contracts.Pos;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Domain.Security;
using SimpleDiscountVerifier.Api.Functions.Http;
using SimpleDiscountVerifier.Api.Infrastructure.Storage;

namespace SimpleDiscountVerifier.Api.Functions.Pos;

public sealed class PosCertificatesFunction(
    PosHmacAuthenticationService authentication,
    ICertificateHistoryRepository history,
    CertificateTransitionService transitions,
    CertificateReturnService returns,
    ILogger<PosCertificatesFunction> logger)
{
    private const string HistoryRoute = "pos/certificates/history";
    private const int HistoryPageSize = 500;
    private const int MaxTableStringLength = 64 * 1024 / sizeof(char);
    private const int MaxBodyBytes = 30_000_000;
    private static readonly TimeSpan WithWaiterReadTimeout = TimeSpan.FromSeconds(35);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ApplicationError InvalidCursor = new(
        "invalid_cursor", "The cursor is invalid for this history request.", HttpStatusCode.BadRequest);

    [Function(nameof(GetPosCertificateState))]
    public async Task<HttpResponseData> GetPosCertificateState(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "pos/certificates/state")]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var input = await ReadAuthenticatedBodyAsync<PosCertificateStateRequest>(request, cancellationToken);
        if (!input.IsSuccess)
        {
            return await WriteErrorAsync(request, input.Error!, cancellationToken);
        }

        if (!CertificateCode.IsValid(input.Value!.Code))
        {
            return await WriteErrorAsync(request, InvalidRequest("A valid code is required."), cancellationToken);
        }

        try
        {
            var current = await history.GetCurrentAsync(input.Value.Code, cancellationToken);
            return current is null
                ? await WriteErrorAsync(request,
                    new ApplicationError("certificate_not_found", "The certificate was not found.", HttpStatusCode.NotFound),
                    cancellationToken)
                : await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK,
                    CertificateStateResponse.FromRecordWithAnswers(current), cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

    [Function(nameof(ListPosCertificatesWithWaiter))]
    public async Task<HttpResponseData> ListPosCertificatesWithWaiter(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "pos/certificates/with-waiter")]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var input = await ReadAuthenticatedBodyAsync<PosCertificatesWithWaiterRequest>(request, cancellationToken);
        if (!input.IsSuccess)
        {
            return await WriteErrorAsync(request, input.Error!, cancellationToken);
        }

        var branchCode = input.Value!.BranchCode;
        if (!IsValidField(branchCode))
        {
            return await WriteErrorAsync(request, InvalidRequest("A valid branchCode is required."), cancellationToken);
        }

        using var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Allow time for the response before the Static Web Apps request limit.
        readDeadline.CancelAfter(WithWaiterReadTimeout);
        IReadOnlyList<CertificateHistoryRecord> records;
        try
        {
            records = await history.ListWithWaiterAsync(branchCode, readDeadline.Token);
            readDeadline.Token.ThrowIfCancellationRequested();
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }

        var response = new PosCertificatesWithWaiterResponse(records.Select(CertificateStateResponse.FromRecord).ToArray());
        return await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK, response, cancellationToken);
    }

    [Function(nameof(RedeemPosCertificate))]
    public async Task<HttpResponseData> RedeemPosCertificate(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "pos/certificates/redeem")]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var input = await ReadAuthenticatedBodyAsync<PosCertificateRedeemRequest>(request, cancellationToken);
        if (!input.IsSuccess)
        {
            return await WriteErrorAsync(request, input.Error!, cancellationToken);
        }

        var body = input.Value!;
        if (!CertificateCode.IsValid(body.Code)
            || !CertificateStateVersion.IsValid(body.ExpectedStateVersion)
            || !IsValidField(body.BranchCode) || !IsValidField(body.BranchName)
            || !IsValidField(body.WaiterCode) || !IsValidField(body.WaiterName)
            || (body.ReceiptNumber is not null && !IsValidField(body.ReceiptNumber)))
        {
            return await WriteErrorAsync(request,
                InvalidRequest("A valid code, state version, branch and waiter are required. Receipt number is optional."),
                cancellationToken);
        }

        try
        {
            var result = await transitions.ApplyAsync(
                body.Code,
                body.ExpectedStateVersion,
                new CertificateState.WithWaiter(
                    body.BranchCode, body.BranchName, body.WaiterCode, body.WaiterName, body.ReceiptNumber),
                cancellationToken);
            return result.IsSuccess
                ? await WriteStateAsync(request, result.Value!, cancellationToken)
                : await WriteErrorAsync(request, result.Error!, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

    [Function(nameof(ReturnPosCertificates))]
    public async Task<HttpResponseData> ReturnPosCertificates(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "pos/certificates/return")]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var input = await ReadAuthenticatedBodyAsync<PosCertificateReturnRequest>(request, cancellationToken);
        if (!input.IsSuccess)
        {
            return await WriteErrorAsync(request, input.Error!, cancellationToken);
        }

        if (input.Value!.Items is not { Count: > 0 } items)
        {
            return await WriteErrorAsync(request, InvalidRequest("A nonempty items array is required."), cancellationToken);
        }

        var codes = new HashSet<string>(StringComparer.Ordinal);
        var commands = new List<CertificateReturnItem>(items.Count);
        foreach (var item in items)
        {
            if (item is null || !CertificateCode.IsValid(item.Code)
                || !CertificateStateVersion.IsValid(item.ExpectedStateVersion)
                || !IsValidField(item.BranchCode) || !IsValidField(item.BranchName))
            {
                return await WriteErrorAsync(request,
                    InvalidRequest("Each item requires a valid code, state version and branch."), cancellationToken);
            }

            if (!codes.Add(item.Code))
            {
                return await WriteErrorAsync(request, InvalidRequest("Certificate codes must be unique."), cancellationToken);
            }

            commands.Add(new CertificateReturnItem(item.Code, item.ExpectedStateVersion, item.BranchCode, item.BranchName));
        }

        var results = await returns.ReturnAsync(commands, cancellationToken);
        var response = new PosCertificateReturnResponse(results.Select(result => new PosCertificateReturnResult(
            result.Code, result.FailureReason is null ? "ok" : "failed", result.FailureReason)).ToArray());
        return await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK, response, cancellationToken);
    }

    [Function(nameof(GetPosCertificateHistory))]
    public async Task<HttpResponseData> GetPosCertificateHistory(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = HistoryRoute)]
        HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var input = await ReadAuthenticatedBodyAsync<PosCertificateHistoryRequest>(request, cancellationToken);
        if (!input.IsSuccess)
        {
            return await WriteErrorAsync(request, input.Error!, cancellationToken);
        }

        var body = input.Value!;
        if (!CertificateHistoryTimestamp.TryParseUtc(body.FromUtc, out var fromUtc)
            || !CertificateHistoryTimestamp.TryParseUtc(body.ToUtc, out var toUtc)
            || fromUtc >= toUtc)
        {
            return await WriteErrorAsync(request, InvalidRequest(
                "fromUtc and toUtc must be ISO 8601 timestamps ending in Z, with fromUtc earlier than toUtc."),
                cancellationToken);
        }

        string?[] cursorQuery =
            [HistoryRoute, fromUtc.UtcTicks.ToString(CultureInfo.InvariantCulture), toUtc.UtcTicks.ToString(CultureInfo.InvariantCulture)];
        string? continuationToken = null;
        if (body.Cursor.ValueKind != JsonValueKind.Undefined
            && (body.Cursor.ValueKind != JsonValueKind.String
                || !CertificateHistoryCursor.TryDecode(body.Cursor.GetString()!, cursorQuery, out continuationToken)))
        {
            return await WriteErrorAsync(request, InvalidCursor, cancellationToken);
        }

        try
        {
            var page = await history.GetPeriodPageAsync(fromUtc, toUtc, HistoryPageSize, continuationToken, cancellationToken);
            var response = new PosCertificateHistoryResponse(
                page.Items.Select(CertificateStateResponse.FromRecord).ToArray(),
                page.ContinuationToken is { } next ? CertificateHistoryCursor.Encode(cursorQuery, next) : null);
            return await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK, response, cancellationToken);
        }
        catch (RequestFailedException exception) when (
            continuationToken is not null && exception.Status == (int)HttpStatusCode.BadRequest)
        {
            return await WriteErrorAsync(request, InvalidCursor, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

    private async Task<ApplicationResult<T>> ReadAuthenticatedBodyAsync<T>(
        HttpRequestData request,
        CancellationToken cancellationToken) where T : class
    {
        var clientId = GetHeader(request, "x-client-id");
        var timestamp = GetHeader(request, "x-timestamp");
        var signature = GetHeader(request, "x-signature");
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(timestamp)
            || string.IsNullOrWhiteSpace(signature))
        {
            return ApplicationResult<T>.Failure(
                new ApplicationError(PosErrorCodes.Unauthorized, "POS authentication failed.", HttpStatusCode.Unauthorized));
        }

        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            // Match the Static Web Apps request size quota.
            if (body.Length + count > MaxBodyBytes)
            {
                return ApplicationResult<T>.Failure(new ApplicationError(
                    "request_too_large", "The request body exceeds 30 MB.", HttpStatusCode.RequestEntityTooLarge));
            }

            body.Write(buffer, 0, count);
        }

        var bytes = body.GetBuffer().AsSpan(0, (int)body.Length);
        var auth = authentication.Authenticate(new PosAuthenticateCommand(
            request.Method,
            request.Url.AbsolutePath,
            timestamp,
            SecretHasher.Sha256Hex(bytes),
            clientId,
            signature));
        if (!auth.IsSuccess)
        {
            return ApplicationResult<T>.Failure(auth.Error!);
        }

        try
        {
            if (JsonSerializer.Deserialize<T>(bytes, JsonOptions) is { } value)
            {
                return ApplicationResult<T>.Success(value);
            }
        }
        catch (JsonException)
        {
            return ApplicationResult<T>.Failure(InvalidRequest("Request body must be a valid JSON object."));
        }

        return ApplicationResult<T>.Failure(InvalidRequest("Request body must be a valid JSON object."));
    }

    private static string? GetHeader(HttpRequestData request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static bool IsValidField([NotNullWhen(true)] string? value) =>
        value is { Length: <= MaxTableStringLength } && !string.IsNullOrWhiteSpace(value);

    private static ApplicationError InvalidRequest(string message) =>
        new("invalid_request", message, HttpStatusCode.BadRequest);

    private static Task<HttpResponseData> WriteStateAsync(
        HttpRequestData request, CertificateHistoryRecord record, CancellationToken cancellationToken) =>
        HttpResponseWriter.WriteJsonAsync(
            request, HttpStatusCode.OK, CertificateStateResponse.FromRecord(record), cancellationToken);

    private static Task<HttpResponseData> WriteErrorAsync(
        HttpRequestData request, ApplicationError error, CancellationToken cancellationToken) =>
        HttpResponseWriter.WriteJsonAsync(request, error.StatusCode,
            new { error = new { code = error.Code, message = error.Message } }, cancellationToken);

    private Task<HttpResponseData> WriteStorageUnavailableAsync(
        HttpRequestData request, CancellationToken cancellationToken)
    {
        logger.LogWarning("Certificate storage is temporarily unavailable.");
        return WriteErrorAsync(request,
            new ApplicationError("storage_unavailable", "Certificate storage is temporarily unavailable.",
                HttpStatusCode.ServiceUnavailable),
            cancellationToken);
    }
}
