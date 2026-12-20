using System.Globalization;

namespace SimpleDiscountVerifier.Api.Functions.Http;

internal static class CertificateHistoryTimestamp
{
    public static bool TryParseUtc(string? value, out DateTimeOffset result)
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
}
