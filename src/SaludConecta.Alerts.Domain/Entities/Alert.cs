using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Events;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.ValueObjects;

namespace SaludConecta.Alerts.Domain.Entities;

public sealed class Alert
{
    private readonly List<EvidenceReference> _evidenceReferences = [];
    private readonly List<AlertReview> _reviews = [];
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid AlertId { get; private set; }
    public Guid PatientId { get; private set; }
    public RuleReference Rule { get; private set; } = null!;
    public AlertPriority Priority { get; private set; }
    public AlertStatus Status { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public AlertFingerprint Fingerprint { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyCollection<EvidenceReference> EvidenceReferences => _evidenceReferences.AsReadOnly();
    public IReadOnlyCollection<AlertReview> Reviews => _reviews.AsReadOnly();
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    private Alert() { }

    public static Alert Create(
        Guid patientId,
        RuleReference rule,
        AlertPriority priority,
        string title,
        IEnumerable<EvidenceReference> evidenceReferences,
        DateTimeOffset? createdAt = null)
    {
        if (patientId == Guid.Empty)
            throw new DomainValidationException("PatientId is required.");
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainValidationException("Alert title is required.");

        var evidenceList = evidenceReferences.ToList();
        if (evidenceList.Count == 0)
            throw new DomainValidationException("At least one evidence reference is required.");

        var alertId = Guid.NewGuid();
        var timestamp = createdAt ?? DateTimeOffset.UtcNow;

        var boundEvidence = evidenceList
            .Select(e => new EvidenceReference(alertId, e.ResourceId, e.ResourceType, e.ResourceVersion))
            .ToList();

        var fingerprint = AlertFingerprint.Compute(patientId, rule.RuleId, rule.Version, boundEvidence);

        var alert = new Alert
        {
            AlertId = alertId,
            PatientId = patientId,
            Rule = rule,
            Priority = priority,
            Status = AlertStatus.New,
            Title = title.Trim(),
            Fingerprint = fingerprint,
            CreatedAt = timestamp
        };

        alert._evidenceReferences.AddRange(boundEvidence);

        if (priority == AlertPriority.High)
        {
            alert._domainEvents.Add(new AlertGeneratedDomainEvent(
                Guid.NewGuid(),
                alert.AlertId,
                alert.PatientId,
                alert.Rule.RuleId,
                alert.Rule.Version,
                alert.Priority,
                timestamp));
        }

        return alert;
    }

    public AlertReview AddReview(
        Guid reviewerId,
        string reviewerFullName,
        ReviewDecision decision,
        ReviewObservation observation,
        DateTimeOffset? reviewedAt = null)
    {
        if (reviewerId == Guid.Empty)
            throw new DomainValidationException("ReviewerId is required.");

        var timestamp = reviewedAt ?? DateTimeOffset.UtcNow;
        var review = new AlertReview(
            Guid.NewGuid(),
            AlertId,
            reviewerId,
            string.IsNullOrWhiteSpace(reviewerFullName) ? "Profesional" : reviewerFullName.Trim(),
            decision,
            observation,
            timestamp);

        _reviews.Add(review);
        Status = AlertStatus.Reviewed;

        _domainEvents.Add(new AlertReviewedDomainEvent(
            Guid.NewGuid(),
            AlertId,
            review.ReviewId,
            review.Decision,
            timestamp));

        return review;
    }

    public IReadOnlyCollection<ClinicalCategory> GetRequiredClinicalCategories()
    {
        var categories = new HashSet<ClinicalCategory>();

        foreach (var evidence in _evidenceReferences)
        {
            if (TryMapResourceTypeToCategory(evidence.ResourceType, out var category))
            {
                categories.Add(category);
            }
        }

        if (categories.Count == 0)
        {
            switch (Rule.RuleId.ToUpperInvariant())
            {
                case "R1":
                    categories.Add(ClinicalCategory.Allergies);
                    categories.Add(ClinicalCategory.Medications);
                    break;
                case "R2":
                    categories.Add(ClinicalCategory.Conditions);
                    break;
                case "R3":
                    categories.Add(ClinicalCategory.Medications);
                    break;
                case "R4":
                    categories.Add(ClinicalCategory.Observations);
                    break;
            }
        }

        return categories.ToList();
    }

    public void ClearDomainEvents() => _domainEvents.Clear();

    public static bool TryMapResourceTypeToCategory(string resourceType, out ClinicalCategory category)
    {
        switch (resourceType)
        {
            case "AllergyIntolerance":
                category = ClinicalCategory.Allergies;
                return true;
            case "Condition":
                category = ClinicalCategory.Conditions;
                return true;
            case "MedicationStatement":
                category = ClinicalCategory.Medications;
                return true;
            case "Observation":
                category = ClinicalCategory.Observations;
                return true;
            case "Encounter":
                category = ClinicalCategory.Encounters;
                return true;
            case "DocumentReference":
                category = ClinicalCategory.Documents;
                return true;
            default:
                category = default;
                return false;
        }
    }
}
