using System.Diagnostics.CodeAnalysis;

namespace SimpleDiscountVerifier.Api.Domain.Certificates;

public static class CertificateCode
{
    public static bool IsValid([NotNullWhen(true)] string? code) =>
        code is { Length: > 0 and <= 1024 }
        && code.IndexOfAny(['/', '\\', '#', '?']) < 0
        && !code.Any(char.IsControl);
}
