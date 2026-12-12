using System.Globalization;

namespace SimpleDiscountVerifier.Api.Domain.Certificates;

public static class CertificateStateVersion
{
    public const string RegistrationKey = "9999999999999999999";

    public static string? TryGetNext(string version)
    {
        if (version.Length != RegistrationKey.Length
            || version.AsSpan().ContainsAnyExceptInRange('0', '9')
            || !ulong.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            || value == 0)
        {
            return null;
        }

        return (value - 1).ToString("D19", CultureInfo.InvariantCulture);
    }
}
