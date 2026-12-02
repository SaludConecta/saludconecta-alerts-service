using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.ValueObjects;

namespace SaludConecta.Alerts.Domain.Entities;

public sealed class EvidenceReference
{
    public Guid Id { get; private set; }
    public Guid AlertId { get; private set; }
    public Guid ResourceId { get; private set; }
    public string ResourceType { get; private set; } = string.Empty;
    public string ResourceVersion { get; private set; } = string.Empty;

    private EvidenceReference() { }

    public EvidenceReference(Guid alertId, Guid resourceId, string resourceType, string resourceVersion)
    {
        if (resourceId == Guid.Empty)
            throw new DomainValidationException("ResourceId is required.");
        if (string.IsNullOrWhiteSpace(resourceType))
            throw new DomainValidationException("ResourceType is required.");
        if (string.IsNullOrWhiteSpace(resourceVersion))
            throw new DomainValidationException("ResourceVersion is required.");

        Id = Guid.NewGuid();
        AlertId = alertId;
        ResourceId = resourceId;
        ResourceType = resourceType.Trim();
        ResourceVersion = resourceVersion.Trim();
    }

    public static EvidenceReference CreateDetached(Guid resourceId, string resourceType, string resourceVersion)
        => new(Guid.Empty, resourceId, resourceType, resourceVersion);
}

public sealed class AlertReview
{
    public Guid ReviewId { get; private set; }
    public Guid AlertId { get; private set; }
    public Guid ReviewerId { get; private set; }
    public string ReviewerFullName { get; private set; } = string.Empty;
    public ReviewDecision Decision { get; private set; }
    public ReviewObservation Observation { get; private set; } = null!;
    public DateTimeOffset ReviewedAt { get; private set; }

    private AlertReview() { }

    internal AlertReview(
        Guid reviewId,
        Guid alertId,
        Guid reviewerId,
        string reviewerFullName,
        ReviewDecision decision,
        ReviewObservation observation,
        DateTimeOffset reviewedAt)
    {
        ReviewId = reviewId;
        AlertId = alertId;
        ReviewerId = reviewerId;
        ReviewerFullName = reviewerFullName;
        Decision = decision;
        Observation = observation;
        ReviewedAt = reviewedAt;
    }
}

public sealed class RuleDefinition
{
    public string RuleId { get; private set; } = string.Empty;
    public int Version { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public AlertPriority Priority { get; private set; }
    public RuleStatus Status { get; private set; }

    private RuleDefinition() { }

    public RuleDefinition(string ruleId, int version, string description, AlertPriority priority, RuleStatus status = RuleStatus.Enabled)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
            throw new DomainValidationException("RuleId is required.");
        if (version <= 0)
            throw new DomainValidationException("Version must be positive.");
        if (string.IsNullOrWhiteSpace(description))
            throw new DomainValidationException("Description is required.");

        RuleId = ruleId.Trim();
        Version = version;
        Description = description.Trim();
        Priority = priority;
        Status = status;
    }

    public void Enable() => Status = RuleStatus.Enabled;
    public void Disable() => Status = RuleStatus.Disabled;
}
