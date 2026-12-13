using Azure;

namespace SimpleDiscountVerifier.Api.Infrastructure.Storage;

internal static class CertificateStorageFailure
{
    public static bool IsTemporary(Exception exception) => exception switch
    {
        RequestFailedException failure => failure.Status is 0 or 408 or 429 or >= 500 and <= 599,
        OperationCanceledException or TimeoutException => true,
        AggregateException { InnerExceptions.Count: > 0 } retries => retries.InnerExceptions.All(IsTemporary),
        _ => false
    };
}
