using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Repositories;

public interface IAlertRepository
{
    Task<bool> ExistsByFingerprintAsync(string fingerprint, CancellationToken cancellationToken = default);
    Task<Alert?> GetByIdAsync(Guid alertId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Alert>> GetByPatientIdAsync(
        Guid patientId,
        AlertPriority? priority = null,
        AlertStatus? status = null,
        CancellationToken cancellationToken = default);
    Task AddAsync(Alert alert, CancellationToken cancellationToken = default);
}

public interface IRuleDefinitionRepository
{
    Task<IReadOnlyList<RuleDefinition>> GetEnabledAsync(CancellationToken cancellationToken = default);
    Task<RuleDefinition?> GetAsync(string ruleId, int version, CancellationToken cancellationToken = default);
    Task UpsertAsync(RuleDefinition ruleDefinition, CancellationToken cancellationToken = default);
}

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
