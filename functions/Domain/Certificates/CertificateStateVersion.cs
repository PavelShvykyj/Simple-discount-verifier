using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace SimpleDiscountVerifier.Api.Domain.Certificates;

public static class CertificateStateVersion
{
    public const string RegistrationKey = "9999999999999999999";

    public static bool IsValid([NotNullWhen(true)] string? version) =>
        version is { Length: 19 } && !version.AsSpan().ContainsAnyExceptInRange('0', '9');

    public static string? TryGetNext(string version)
    {
        if (!IsValid(version)
            || !ulong.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value == 0)
        {
            return null;
        }

        return (value - 1).ToString("D19", CultureInfo.InvariantCulture);
    }
}
