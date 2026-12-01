namespace SaludConecta.Alerts.Domain.Enums;

public enum AlertPriority
{
    Low = 1,
    Medium = 2,
    High = 3
}

public enum AlertStatus
{
    New = 1,
    Reviewed = 2
}

public enum ReviewDecision
{
    Confirmed = 1,
    Dismissed = 2,
    NeedsFollowUp = 3
}

public enum RuleStatus
{
    Enabled = 1,
    Disabled = 2
}

public enum ClinicalCategory
{
    Allergies = 1,
    Conditions = 2,
    Medications = 3,
    Observations = 4,
    Encounters = 5,
    Documents = 6
}
