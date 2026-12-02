using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Application.Queries;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Interfaces.Resources;

namespace SaludConecta.Alerts.Interfaces.Assemblers;

public static class AlertAssembler
{
    public static AlertResource ToResource(Alert alert) => new(
        AlertId: alert.AlertId,
        PatientId: alert.PatientId,
        Rule: new AlertRuleResource(
            RuleId: alert.Rule.RuleId,
            Version: alert.Rule.Version,
            Description: alert.Rule.Description),
        Priority: ToContractPriority(alert.Priority),
        Status: ToContractStatus(alert.Status),
        Title: alert.Title,
        CreatedAt: alert.CreatedAt);

    public static AlertListResource ToListResource(GetPatientAlertsResult result) => new(
        Items: result.Items.Select(ToResource).ToList(),
        Message: result.Message);

    public static IReadOnlyList<AlertEvidenceItemResource> ToEvidenceResources(
        IReadOnlyList<ClinicalEvidenceItemDto> items) =>
        items.Select(item => new AlertEvidenceItemResource(
            ResourceId: item.ResourceId,
            ResourceType: item.ResourceType,
            Display: item.Display,
            Value: item.Value,
            Date: item.Date,
            Provenance: new ProvenanceResource(
                SourceId: item.Provenance.SourceId,
                EstablishmentId: item.Provenance.EstablishmentId,
                EstablishmentName: item.Provenance.EstablishmentName,
                RecordedAt: item.Provenance.RecordedAt,
                Author: item.Provenance.Author,
                ValidationStatus: item.Provenance.ValidationStatus))).ToList();

    public static string ToContractPriority(AlertPriority priority) => priority switch
    {
        AlertPriority.High => "HIGH",
        AlertPriority.Medium => "MEDIUM",
        AlertPriority.Low => "LOW",
        _ => "LOW"
    };

    public static string ToContractStatus(AlertStatus status) => status switch
    {
        AlertStatus.New => "NEW",
        AlertStatus.Reviewed => "REVIEWED",
        _ => "NEW"
    };

    public static AlertReviewResource ToReviewResource(AlertReview review) => new(
        ReviewId: review.ReviewId,
        Decision: ToContractDecision(review.Decision),
        Observation: review.Observation.Value,
        Reviewer: new ReviewerResource(
            Id: review.ReviewerId,
            FullName: review.ReviewerFullName),
        ReviewedAt: review.ReviewedAt);

    public static string ToContractDecision(ReviewDecision decision) => decision switch
    {
        ReviewDecision.Confirmed => "CONFIRMED",
        ReviewDecision.Dismissed => "DISMISSED",
        ReviewDecision.NeedsFollowUp => "NEEDS_FOLLOW_UP",
        _ => "DISMISSED"
    };
}
