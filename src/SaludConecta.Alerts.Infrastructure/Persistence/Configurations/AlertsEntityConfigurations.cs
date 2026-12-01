using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.ValueObjects;
using SaludConecta.Alerts.Infrastructure.Persistence.Entities;

namespace SaludConecta.Alerts.Infrastructure.Persistence.Configurations;

public sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.ToTable("alerts");

        builder.HasKey(a => a.AlertId);
        builder.Property(a => a.AlertId).HasColumnName("alert_id").ValueGeneratedNever();
        builder.Property(a => a.PatientId).HasColumnName("patient_id").IsRequired();

        builder.OwnsOne(a => a.Rule, rule =>
        {
            rule.Property(r => r.RuleId).HasColumnName("rule_id").HasMaxLength(32).IsRequired();
            rule.Property(r => r.Version).HasColumnName("rule_version").IsRequired();
            rule.Property(r => r.Description).HasColumnName("rule_description").HasMaxLength(500).IsRequired();
        });

        builder.Property(a => a.Priority)
            .HasColumnName("priority")
            .IsRequired();

        builder.Property(a => a.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(a => a.Title)
            .HasColumnName("title")
            .HasMaxLength(300)
            .IsRequired();

        builder.Property(a => a.Fingerprint)
            .HasColumnName("fingerprint")
            .HasMaxLength(64)
            .HasConversion(
                fp => fp.Value,
                value => new AlertFingerprint(value))
            .IsRequired();

        builder.HasIndex(a => a.Fingerprint)
            .IsUnique()
            .HasDatabaseName("ix_alerts_fingerprint");

        builder.HasIndex(a => new { a.PatientId, a.Priority, a.CreatedAt })
            .HasDatabaseName("ix_alerts_patient_priority_created");

        builder.Property(a => a.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Ignore(a => a.DomainEvents);

        builder.HasMany(a => a.EvidenceReferences)
            .WithOne()
            .HasForeignKey(e => e.AlertId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(a => a.EvidenceReferences)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(a => a.Reviews)
            .WithOne()
            .HasForeignKey(r => r.AlertId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(a => a.Reviews)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class EvidenceReferenceConfiguration : IEntityTypeConfiguration<EvidenceReference>
{
    public void Configure(EntityTypeBuilder<EvidenceReference> builder)
    {
        builder.ToTable("alert_evidence_references");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.AlertId).HasColumnName("alert_id").IsRequired();
        builder.Property(e => e.ResourceId).HasColumnName("resource_id").IsRequired();
        builder.Property(e => e.ResourceType).HasColumnName("resource_type").HasMaxLength(64).IsRequired();
        builder.Property(e => e.ResourceVersion).HasColumnName("resource_version").HasMaxLength(64).IsRequired();

        builder.HasIndex(e => e.AlertId).HasDatabaseName("ix_alert_evidence_references_alert_id");
    }
}

public sealed class AlertReviewConfiguration : IEntityTypeConfiguration<AlertReview>
{
    public void Configure(EntityTypeBuilder<AlertReview> builder)
    {
        builder.ToTable("alert_reviews");

        builder.HasKey(r => r.ReviewId);
        builder.Property(r => r.ReviewId).HasColumnName("review_id").ValueGeneratedNever();
        builder.Property(r => r.AlertId).HasColumnName("alert_id").IsRequired();
        builder.Property(r => r.ReviewerId).HasColumnName("reviewer_id").IsRequired();
        builder.Property(r => r.ReviewerFullName).HasColumnName("reviewer_full_name").HasMaxLength(200).IsRequired();
        builder.Property(r => r.Decision)
            .HasColumnName("decision")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();
        builder.Property(r => r.Observation)
            .HasColumnName("observation")
            .HasMaxLength(ReviewObservation.MaxLength)
            .HasConversion(
                o => o.Value,
                v => new ReviewObservation(v))
            .IsRequired();
        builder.Property(r => r.ReviewedAt).HasColumnName("reviewed_at").IsRequired();

        builder.HasIndex(r => r.AlertId).HasDatabaseName("ix_alert_reviews_alert_id");
    }
}

public sealed class RuleDefinitionConfiguration : IEntityTypeConfiguration<RuleDefinition>
{
    public void Configure(EntityTypeBuilder<RuleDefinition> builder)
    {
        builder.ToTable("rule_definitions");

        builder.HasKey(r => new { r.RuleId, r.Version });
        builder.Property(r => r.RuleId).HasColumnName("rule_id").HasMaxLength(32);
        builder.Property(r => r.Version).HasColumnName("version");
        builder.Property(r => r.Description).HasColumnName("description").HasMaxLength(500).IsRequired();
        builder.Property(r => r.Priority).HasColumnName("priority").IsRequired();
        builder.Property(r => r.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.HasData(
            new RuleDefinition("R1", 1, "Alergia registrada a una sustancia presente en un medicamento activo", AlertPriority.High, RuleStatus.Enabled),
            new RuleDefinition("R2", 1, "Diagnóstico duplicado activo en dos fuentes con fechas distintas", AlertPriority.Low, RuleStatus.Enabled),
            new RuleDefinition("R3", 1, "Medicamento activo duplicado en dos fuentes", AlertPriority.Medium, RuleStatus.Enabled),
            new RuleDefinition("R4", 1, "Resultado de laboratorio fuera de rango crítico", AlertPriority.High, RuleStatus.Enabled));
    }
}

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id");
        builder.Property(o => o.EventId).HasColumnName("event_id").IsRequired();
        builder.Property(o => o.EventType).HasColumnName("event_type").HasMaxLength(128).IsRequired();
        builder.Property(o => o.RoutingKey).HasColumnName("routing_key").HasMaxLength(128).IsRequired();
        builder.Property(o => o.Version).HasColumnName("version").IsRequired();
        builder.Property(o => o.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128).IsRequired();
        builder.Property(o => o.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        builder.Property(o => o.OccurredAt).HasColumnName("occurred_at").IsRequired();
        builder.Property(o => o.ProcessedAt).HasColumnName("processed_at");
        builder.Property(o => o.RetryCount).HasColumnName("retry_count").IsRequired();
        builder.Property(o => o.LastError).HasColumnName("last_error").HasMaxLength(1000);

        builder.HasIndex(o => o.ProcessedAt).HasDatabaseName("ix_outbox_messages_processed_at");
    }
}

public sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox_messages");

        builder.HasKey(i => i.EventId);
        builder.Property(i => i.EventId).HasColumnName("event_id");
        builder.Property(i => i.EventType).HasColumnName("event_type").HasMaxLength(128).IsRequired();
        builder.Property(i => i.ProcessedAt).HasColumnName("processed_at").IsRequired();
    }
}
