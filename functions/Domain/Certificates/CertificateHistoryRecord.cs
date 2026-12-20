namespace SimpleDiscountVerifier.Api.Domain.Certificates;

public sealed record CertificateHistoryRecord(
    string Code,
    decimal Nominal,
    string StateVersion,
    DateTimeOffset EffectiveAtUtc,
    CertificateState State);
