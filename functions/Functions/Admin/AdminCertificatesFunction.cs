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
using SimpleDiscountVerifier.Api.Contracts.Common;
using SimpleDiscountVerifier.Api.Domain.Certificates;
using SimpleDiscountVerifier.Api.Domain.CustomerProfiles;
using SimpleDiscountVerifier.Api.Functions.Http;
using SimpleDiscountVerifier.Api.Infrastructure.Storage;

namespace SimpleDiscountVerifier.Api.Functions.Admin;

public sealed class AdminCertificatesFunction(
    CertificateTransitionService transitions,
    CertificateTransitionPolicy policy,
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
        QuestionnaireInputAnswer?[]? suppliedAnswers = null;
        try
        {
            body = await JsonSerializer.DeserializeAsync<CertificateIssueRequest>(
                request.Body, JsonOptions, cancellationToken);

            if (body is not null && body.Answers.ValueKind != JsonValueKind.Undefined)
            {
                if (body.Answers.ValueKind != JsonValueKind.Array)
                {
                    return await WriteInvalidRequestAsync(request, "answers must be an array.", cancellationToken);
                }

                suppliedAnswers = body.Answers.Deserialize<QuestionnaireInputAnswer?[]>(JsonOptions);
            }
        }
        catch (JsonException)
        {
            return await WriteInvalidRequestAsync(request, "Request body must be valid JSON.", cancellationToken);
        }

        if (body is null || !CertificateCode.IsValid(body.Code)
            || !CertificateStateVersion.IsValid(body.ExpectedStateVersion)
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

        CertificateAnswer[]? answers = null;
        if (suppliedAnswers is not null)
        {
            if (suppliedAnswers.Any(answer => answer is null))
            {
                return await WriteInvalidRequestAsync(request, "answers must contain answer objects.", cancellationToken);
            }

            var validation = QuestionnaireDefinition.Validate(suppliedAnswers.Select(answer => answer!));
            if (validation.Value is not { } validatedAnswers)
            {
                return await WriteInvalidRequestAsync(request, "answers contains invalid questionnaire data.", cancellationToken);
            }

            if (!validatedAnswers.Any(answer => answer.Code == "fullName" && answer.Value == body.CustomerName))
            {
                return await WriteInvalidRequestAsync(request, "The fullName answer must match customerName.", cancellationToken);
            }

            answers = validatedAnswers.Where(answer => answer.Value is not null)
                .Select(answer => new CertificateAnswer(answer.Code, answer.Value!)).ToArray();
        }

        try
        {
            var result = await transitions.ApplyAsync(
                body.Code, body.ExpectedStateVersion,
                new CertificateState.WithCustomer(body.CustomerPhone, body.CustomerName, answers),
                cancellationToken);

            return result.IsSuccess
                ? await HttpResponseWriter.WriteJsonAsync(
                    request, HttpStatusCode.OK, CertificateStateResponse.FromRecordWithAnswers(result.Value!), cancellationToken)
                : await WriteErrorAsync(request, result.Error!, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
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
        if (!query.TryGetValue("certificateCode", out var codes) || codes.Count != 1 || !CertificateCode.IsValid(codes[0]))
        {
            return await WriteInvalidRequestAsync(request, "A valid certificateCode is required.", cancellationToken);
        }

        var code = codes[0]!;
        DateTimeOffset? atUtc = null;
        if (query.TryGetValue("atUtc", out var dates))
        {
            if (dates.Count != 1 || !CertificateHistoryTimestamp.TryParseUtc(dates[0], out var parsedAtUtc))
            {
                return await WriteInvalidRequestAsync(
                    request, "atUtc must be an ISO 8601 timestamp ending in Z.", cancellationToken);
            }

            atUtc = parsedAtUtc;
        }

        string?[] cursorQuery =
            [AdminApiRoutes.BackofficeCertificateHistory, code, atUtc?.UtcTicks.ToString(CultureInfo.InvariantCulture)];
        string? continuationToken = null;
        if (query.TryGetValue("cursor", out var cursors)
            && (cursors.Count != 1 || cursors[0] is not { Length: > 0 } cursor
                || !CertificateHistoryCursor.TryDecode(cursor, cursorQuery, out continuationToken)))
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

            if (continuationToken is null && page.Items.Count > 0)
            {
                current = page.Items[0];
            }

            var response = new CertificateHistoryResponse(
                CertificateStateResponse.FromRecord(current),
                page.Items.Select(CertificateStateResponse.FromRecord).ToArray(),
                page.ContinuationToken is { } next ? CertificateHistoryCursor.Encode(cursorQuery, next) : null,
                policy.GetAllowedTransitions(),
                stateAtUtc);
            return await HttpResponseWriter.WriteJsonAsync(request, HttpStatusCode.OK, response, cancellationToken);
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested && CertificateStorageFailure.IsTemporary(exception))
        {
            return await WriteStorageUnavailableAsync(request, cancellationToken);
        }
    }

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
