using System.Security.Cryptography;
using System.Text;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Exceptions;

namespace SaludConecta.Alerts.Domain.ValueObjects;

public sealed record RuleReference
{
    public string RuleId { get; }
    public int Version { get; }
    public string Description { get; }

    public RuleReference(string ruleId, int version, string description)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
            throw new DomainValidationException("RuleId is required.");
        if (version <= 0)
            throw new DomainValidationException("Rule version must be positive.");
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainValidationException("Rule description is required.");

        RuleId = ruleId.Trim();
        Version = version;
        Description = description.Trim();
    }
}

public sealed record AlertFingerprint
{
    public string Value { get; }

    public AlertFingerprint(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("Fingerprint is required.");

        Value = value;
    }

    public static AlertFingerprint Compute(
        Guid patientId,
        string ruleId,
        int ruleVersion,
        IEnumerable<EvidenceReference> evidenceReferences)
    {
        var orderedEvidence = evidenceReferences
            .Select(e => $"{e.ResourceId:D}:{e.ResourceVersion}")
            .OrderBy(s => s, StringComparer.Ordinal);

        var raw = $"{patientId:D}|{ruleId}|{ruleVersion}|{string.Join(",", orderedEvidence)}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return new AlertFingerprint(Convert.ToHexStringLower(hashBytes));
    }
}

public sealed record ReviewObservation
{
    public const int MinLength = 5;
    public const int MaxLength = 500;

    public string Value { get; }

    public ReviewObservation(string? value)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new DomainValidationException(
                "La observación es obligatoria.",
                new Dictionary<string, string[]>
                {
                    ["observation"] = ["La observación es obligatoria."]
                });
        }

        if (trimmed.Length < MinLength || trimmed.Length > MaxLength)
        {
            throw new DomainValidationException(
                $"La observación debe tener entre {MinLength} y {MaxLength} caracteres.",
                new Dictionary<string, string[]>
                {
                    ["observation"] = [$"La observación debe tener entre {MinLength} y {MaxLength} caracteres."]
                });
        }

        Value = trimmed;
    }
}
