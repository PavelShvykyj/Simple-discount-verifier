using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace SimpleDiscountVerifier.Api.Functions.Admin;

internal static class CertificateHistoryCursor
{
    public static string Encode(string code, DateTimeOffset? atUtc, string continuationToken) =>
        $"{Checksum(code, atUtc, continuationToken)}.{WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(continuationToken))}";

    public static bool TryDecode(string cursor, string code, DateTimeOffset? atUtc, out string? continuationToken)
    {
        continuationToken = null;
        var separator = cursor.IndexOf('.');
        if (separator != SHA256.HashSizeInBytes * 2)
        {
            return false;
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(cursor[(separator + 1)..]));
        }
        catch (FormatException)
        {
            return false;
        }

        // Azure.Data.Tables serializes the two continuation headers separated by a space.
        if (string.IsNullOrWhiteSpace(token) || !token.Contains(' ') || token.Any(char.IsControl)
            || !cursor.AsSpan(0, separator).SequenceEqual(Checksum(code, atUtc, token)))
        {
            return false;
        }

        continuationToken = token;
        return true;
    }

    // The checksum binds the continuation to its query. Access is enforced by Static Web Apps.
    private static string Checksum(string code, DateTimeOffset? atUtc, string token) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new[] { AdminApiRoutes.BackofficeCertificateHistory, code, atUtc?.UtcTicks.ToString(CultureInfo.InvariantCulture), token })));
}
