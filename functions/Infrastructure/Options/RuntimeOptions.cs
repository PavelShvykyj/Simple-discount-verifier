namespace SimpleDiscountVerifier.Api.Infrastructure.Options;

public sealed class RuntimeOptions
{
    public int BarcodeTtlSeconds { get; set; }

    public string DiscountRuntimeRetentionHours { get; set; } = string.Empty;

    public string AuditEventsRetentionDays { get; set; } = string.Empty;

    public string CertificateHistoryRetentionDays { get; set; } = string.Empty;

    public string CleanupAutomationKey { get; set; } = string.Empty;
}
