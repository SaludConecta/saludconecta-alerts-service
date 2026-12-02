using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.ValueObjects;
using SaludConecta.Alerts.Infrastructure.Persistence.Entities;

namespace SaludConecta.Alerts.Infrastructure.Persistence.Repositories;

public sealed class AlertRepository : IAlertRepository
{
    private readonly AlertsDbContext _dbContext;

    public AlertRepository(AlertsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> ExistsByFingerprintAsync(string fingerprint, CancellationToken cancellationToken = default)
    {
        var fp = new AlertFingerprint(fingerprint);
        return _dbContext.Alerts.AnyAsync(a => a.Fingerprint == fp, cancellationToken);
    }

    public Task<Alert?> GetByIdAsync(Guid alertId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Alerts
            .Include(a => a.EvidenceReferences)
            .Include(a => a.Reviews)
            .FirstOrDefaultAsync(a => a.AlertId == alertId, cancellationToken);
    }

    public async Task<IReadOnlyList<Alert>> GetByPatientIdAsync(
        Guid patientId,
        AlertPriority? priority = null,
        AlertStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Alerts
            .Include(a => a.EvidenceReferences)
            .Where(a => a.PatientId == patientId);

        if (priority.HasValue)
            query = query.Where(a => a.Priority == priority.Value);

        if (status.HasValue)
            query = query.Where(a => a.Status == status.Value);

        return await query
            .OrderByDescending(a => a.Priority)
            .ThenByDescending(a => a.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Alert alert, CancellationToken cancellationToken = default)
    {
        await _dbContext.Alerts.AddAsync(alert, cancellationToken);
    }
}

public sealed class RuleDefinitionRepository : IRuleDefinitionRepository
{
    private readonly AlertsDbContext _dbContext;

    public RuleDefinitionRepository(AlertsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<RuleDefinition>> GetEnabledAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.RuleDefinitions
            .Where(r => r.Status == RuleStatus.Enabled)
            .ToListAsync(cancellationToken);
    }

    public Task<RuleDefinition?> GetAsync(string ruleId, int version, CancellationToken cancellationToken = default)
    {
        return _dbContext.RuleDefinitions
            .FirstOrDefaultAsync(r => r.RuleId == ruleId && r.Version == version, cancellationToken);
    }

    public async Task UpsertAsync(RuleDefinition ruleDefinition, CancellationToken cancellationToken = default)
    {
        var existing = await GetAsync(ruleDefinition.RuleId, ruleDefinition.Version, cancellationToken);
        if (existing is null)
        {
            await _dbContext.RuleDefinitions.AddAsync(ruleDefinition, cancellationToken);
        }
        else
        {
            _dbContext.Entry(existing).CurrentValues.SetValues(ruleDefinition);
        }
    }
}

public sealed class OutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AlertsDbContext _dbContext;

    public OutboxWriter(AlertsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task EnqueueAsync(
        string eventType,
        string routingKey,
        int version,
        string correlationId,
        object payload,
        CancellationToken cancellationToken = default)
    {
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventId = Guid.NewGuid(),
            EventType = eventType,
            RoutingKey = routingKey,
            Version = version,
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString() : correlationId,
            Payload = JsonSerializer.Serialize(payload, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow,
            RetryCount = 0
        };

        await _dbContext.OutboxMessages.AddAsync(message, cancellationToken);
    }
}

public sealed class InboxStore : IInboxStore
{
    private readonly AlertsDbContext _dbContext;

    public InboxStore(AlertsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> HasBeenProcessedAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        return _dbContext.InboxMessages.AnyAsync(i => i.EventId == eventId, cancellationToken);
    }

    public async Task MarkAsProcessedAsync(Guid eventId, string eventType, CancellationToken cancellationToken = default)
    {
        await _dbContext.InboxMessages.AddAsync(new InboxMessage
        {
            EventId = eventId,
            EventType = eventType,
            ProcessedAt = DateTimeOffset.UtcNow
        }, cancellationToken);
    }
}

public sealed class EfUnitOfWork : IUnitOfWork
{
    private readonly AlertsDbContext _dbContext;

    public EfUnitOfWork(AlertsDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
