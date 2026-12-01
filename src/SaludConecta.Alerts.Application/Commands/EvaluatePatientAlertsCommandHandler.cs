using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Events;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.Rules;
using SaludConecta.Alerts.Domain.ValueObjects;

namespace SaludConecta.Alerts.Application.Commands;

public sealed record EvaluatePatientAlertsCommand(
    Guid PatientId,
    string CorrelationId);

public sealed record EvaluatePatientAlertsResult(
    int AlertsCreated,
    IReadOnlyCollection<Guid> CreatedAlertIds);

public sealed class EvaluatePatientAlertsCommandHandler
    : ICommandHandler<EvaluatePatientAlertsCommand, EvaluatePatientAlertsResult>
{
    private readonly IIntegrationServiceClient _integrationClient;
    private readonly IRuleDefinitionRepository _ruleDefinitionRepository;
    private readonly IAlertRepository _alertRepository;
    private readonly IOutboxWriter _outboxWriter;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEnumerable<IInconsistencyRule> _rules;
    private readonly ILogger<EvaluatePatientAlertsCommandHandler> _logger;

    public EvaluatePatientAlertsCommandHandler(
        IIntegrationServiceClient integrationClient,
        IRuleDefinitionRepository ruleDefinitionRepository,
        IAlertRepository alertRepository,
        IOutboxWriter outboxWriter,
        IUnitOfWork unitOfWork,
        IEnumerable<IInconsistencyRule> rules,
        ILogger<EvaluatePatientAlertsCommandHandler> logger)
    {
        _integrationClient = integrationClient;
        _ruleDefinitionRepository = ruleDefinitionRepository;
        _alertRepository = alertRepository;
        _outboxWriter = outboxWriter;
        _unitOfWork = unitOfWork;
        _rules = rules;
        _logger = logger;
    }

    public async Task<EvaluatePatientAlertsResult> HandleAsync(
        EvaluatePatientAlertsCommand command,
        CancellationToken cancellationToken = default)
    {
        var resources = await _integrationClient.GetIntegratedResourcesAsync(
            command.PatientId,
            command.CorrelationId,
            cancellationToken);

        var enabledDefinitions = await _ruleDefinitionRepository.GetEnabledAsync(cancellationToken);
        var enabledKeys = enabledDefinitions
            .Select(d => (d.RuleId.ToUpperInvariant(), d.Version))
            .ToHashSet();

        var createdIds = new List<Guid>();
        var seenFingerprints = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rule in _rules)
        {
            if (!enabledKeys.Contains((rule.RuleId.ToUpperInvariant(), rule.Version)))
                continue;

            var detections = rule.Evaluate(command.PatientId, resources);

            foreach (var detection in detections)
            {
                var fingerprint = AlertFingerprint.Compute(
                    command.PatientId,
                    rule.RuleId,
                    rule.Version,
                    detection.EvidenceReferences);

                if (!seenFingerprints.Add(fingerprint.Value))
                    continue;

                if (await _alertRepository.ExistsByFingerprintAsync(fingerprint.Value, cancellationToken))
                    continue;

                var alert = Alert.Create(
                    command.PatientId,
                    new RuleReference(rule.RuleId, rule.Version, rule.Description),
                    rule.Priority,
                    detection.Title,
                    detection.EvidenceReferences);

                await _alertRepository.AddAsync(alert, cancellationToken);
                createdIds.Add(alert.AlertId);

                foreach (var domainEvent in alert.DomainEvents)
                {
                    if (domainEvent is AlertGeneratedDomainEvent generatedEvent)
                    {
                        await _outboxWriter.EnqueueAsync(
                            eventType: "AlertGeneratedEvent",
                            routingKey: "alert-generated",
                            version: 1,
                            correlationId: command.CorrelationId,
                            payload: new
                            {
                                alertId = generatedEvent.AlertId,
                                patientId = generatedEvent.PatientId,
                                ruleId = generatedEvent.RuleId,
                                ruleVersion = generatedEvent.RuleVersion,
                                priority = generatedEvent.Priority.ToString().ToUpperInvariant()
                            },
                            cancellationToken: cancellationToken);
                    }
                }

                alert.ClearDomainEvents();

                _logger.LogInformation(
                    "Alert {AlertId} created for patient {PatientId} by rule {RuleId} v{RuleVersion} with priority {Priority}. CorrelationId: {CorrelationId}",
                    alert.AlertId,
                    alert.PatientId,
                    alert.Rule.RuleId,
                    alert.Rule.Version,
                    alert.Priority,
                    command.CorrelationId);
            }
        }

        if (createdIds.Count > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new EvaluatePatientAlertsResult(createdIds.Count, createdIds);
    }
}
