using System.Text.Json;
using SimpleDiscountVerifier.Api.Domain.Certificates;

namespace SimpleDiscountVerifier.Api.Application.Certificates;

public enum CertificateTransitionDecision
{
    Allowed,
    Disallowed,
    InvalidConfiguration
}

public sealed class CertificateTransitionPolicy
{
    private static readonly CertificateTransitionPolicy Invalid = new(null);
    private readonly HashSet<(CertificateStatus From, CertificateStatus To)>? _transitions;

    private CertificateTransitionPolicy(HashSet<(CertificateStatus, CertificateStatus)>? transitions)
    {
        _transitions = transitions;
    }

    public static CertificateTransitionPolicy Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Invalid;
            }

            var sources = new HashSet<CertificateStatus>();
            var transitions = new HashSet<(CertificateStatus, CertificateStatus)>();
            foreach (var rule in document.RootElement.EnumerateObject())
            {
                if (!TryParseStatus(rule.Name, out var from)
                    || !sources.Add(from)
                    || rule.Value.ValueKind != JsonValueKind.Array)
                {
                    return Invalid;
                }

                foreach (var target in rule.Value.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String || !TryParseStatus(target.GetString(), out var to))
                    {
                        return Invalid;
                    }

                    transitions.Add((from, to));
                }
            }

            return new CertificateTransitionPolicy(transitions);
        }
        catch (JsonException)
        {
            return Invalid;
        }
    }

    public CertificateTransitionDecision Check(CertificateStatus from, CertificateStatus to)
    {
        if (_transitions is null)
        {
            return CertificateTransitionDecision.InvalidConfiguration;
        }

        return _transitions.Contains((from, to))
            ? CertificateTransitionDecision.Allowed
            : CertificateTransitionDecision.Disallowed;
    }

    public IReadOnlyDictionary<string, string[]>? GetAllowedTransitions() =>
        _transitions?.GroupBy(transition => transition.From).ToDictionary(
            group => group.Key.ToString(),
            group => group.Select(transition => transition.To.ToString()).Order(StringComparer.Ordinal).ToArray());

    private static bool TryParseStatus(string? name, out CertificateStatus status) =>
        Enum.TryParse(name, out status) && Enum.GetName(status) == name;
}
