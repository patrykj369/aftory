// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Alerts;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Security alerts (PSCP-091, docs/69): rules, alerts, their history and deliveries per organisation; a person's own
// confirmed addresses belong to the person (no tenant_id) and go with the user.

internal sealed class AlertRuleConfiguration : IEntityTypeConfiguration<AlertRule>
{
    public void Configure(EntityTypeBuilder<AlertRule> b)
    {
        b.ToTable("alert_rules");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.ProductIds).HasColumnName("product_ids");
        b.Property(x => x.MinPriority).HasColumnName("min_priority").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.Roles).HasColumnName("roles");
        b.Property(x => x.UserIds).HasColumnName("user_ids");
        b.Property(x => x.Channels).HasColumnName("channels");
        b.Property(x => x.Fallback).HasColumnName("fallback").HasMaxLength(20);
        b.Property(x => x.TeamIds).HasColumnName("team_ids").HasDefaultValueSql("'{}'::uuid[]");
        b.Property(x => x.ResponsibleTeam).HasColumnName("responsible_team").HasDefaultValue(false);
        b.Property(x => x.Reach).HasColumnName("reach").HasMaxLength(20).HasConversion(SnakeEnum.Converter<TeamReach>()).HasDefaultValue(TeamReach.OnCall)
            .HasSentinel((TeamReach)(-1));
        b.Property(x => x.Escalation).HasColumnName("escalation").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<List<EscalationStep>>(v, JsonSerializerOptions.Web) ?? new List<EscalationStep>(),
            new ValueComparer<IReadOnlyList<EscalationStep>>((x, y) => ReferenceEquals(x, y), v => v.Count, v => v));
        b.Property(x => x.QuietFrom).HasColumnName("quiet_from").HasMaxLength(5);
        b.Property(x => x.QuietTo).HasColumnName("quiet_to").HasMaxLength(5);
        b.Property(x => x.TimeZone).HasColumnName("time_zone").HasMaxLength(60);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => x.TenantId);
    }
}

internal sealed class SecurityAlertConfiguration : IEntityTypeConfiguration<SecurityAlert>
{
    public void Configure(EntityTypeBuilder<SecurityAlert> b)
    {
        b.ToTable("security_alerts");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id").HasMaxLength(100);
        b.Property(x => x.Priority).HasColumnName("priority").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.PriorityReasons).HasColumnName("priority_reasons");
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertState>());
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Releases).HasColumnName("releases");
        b.Property(x => x.Matched).HasColumnName("matched");
        b.Property(x => x.Candidates).HasColumnName("candidates");
        b.Property(x => x.Kev).HasColumnName("kev");
        b.Property(x => x.RaisedAt).HasColumnName("raised_at");
        b.Property(x => x.RevisedAt).HasColumnName("revised_at");
        b.Property(x => x.ClockFrom).HasColumnName("clock_from");
        b.Property(x => x.WaitingSince).HasColumnName("waiting_since");
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.Property(x => x.OwnerId).HasColumnName("owner_id");
        b.Property(x => x.TeamId).HasColumnName("team_id");
        b.Property(x => x.AcknowledgedAt).HasColumnName("acknowledged_at");
        b.Property(x => x.AcknowledgedBy).HasColumnName("acknowledged_by");
        b.Property(x => x.ResolvedAt).HasColumnName("resolved_at");
        b.Property(x => x.ResolvedBy).HasColumnName("resolved_by");
        b.Property(x => x.ResolvedReason).HasColumnName("resolved_reason").HasMaxLength(40);
        b.HasIndex(x => new { x.TenantId, x.AdvisoryId, x.ProductId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.State, x.Priority });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Advisories.Advisory>().WithMany().HasForeignKey(x => x.AdvisoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SecurityAlertEventConfiguration : IEntityTypeConfiguration<SecurityAlertEvent>
{
    public void Configure(EntityTypeBuilder<SecurityAlertEvent> b)
    {
        b.ToTable("security_alert_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AlertId).HasColumnName("alert_id");
        b.Property(x => x.At).HasColumnName("at");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(40);
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Priority).HasColumnName("priority").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.Reasons).HasColumnName("reasons");
        b.Property(x => x.Releases).HasColumnName("releases");
        b.Property(x => x.Actor).HasColumnName("actor");
        b.Property(x => x.TeamId).HasColumnName("team_id");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.AlertId, x.At });
        b.HasOne<SecurityAlert>().WithMany().HasForeignKey(x => new { x.TenantId, x.AlertId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AlertDeliveryConfiguration : IEntityTypeConfiguration<AlertDelivery>
{
    public void Configure(EntityTypeBuilder<AlertDelivery> b)
    {
        b.ToTable("alert_deliveries");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AlertId).HasColumnName("alert_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Stage).HasColumnName("stage").HasMaxLength(20);
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertChannel>());
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.WebhookEndpointId).HasColumnName("webhook_endpoint_id");
        b.Property(x => x.WebhookDeliveryId).HasColumnName("webhook_delivery_id");
        b.Property(x => x.RuleId).HasColumnName("rule_id");
        b.Property(x => x.FallbackFor).HasColumnName("fallback_for");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertDeliveryStatus>());
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.NotBefore).HasColumnName("not_before");
        b.Property(x => x.SentAt).HasColumnName("sent_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(500);
        // One message per alert revision, stage, channel and person (or webhook): two rules naming the same person give one.
        b.HasIndex(x => new { x.TenantId, x.AlertId, x.Revision, x.Stage, x.Channel, x.UserId, x.WebhookEndpointId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.HasOne<SecurityAlert>().WithMany().HasForeignKey(x => new { x.TenantId, x.AlertId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AlertPreferenceConfiguration : IEntityTypeConfiguration<AlertPreference>
{
    public void Configure(EntityTypeBuilder<AlertPreference> b)
    {
        b.ToTable("alert_preferences");
        b.HasKey(x => new { x.TenantId, x.UserId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.Channels).HasColumnName("channels");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
    }
}

internal sealed class AlertContactConfiguration : IEntityTypeConfiguration<AlertContact>
{
    public void Configure(EntityTypeBuilder<AlertContact> b)
    {
        b.ToTable("alert_contacts");
        b.HasKey(x => new { x.UserId, x.Channel });
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertChannel>());
        b.Property(x => x.AddressProtected).HasColumnName("address_protected");
        b.Property(x => x.Hint).HasColumnName("hint").HasMaxLength(100);
        b.Property(x => x.VerifiedAt).HasColumnName("verified_at");
        b.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(64);
        b.Property(x => x.CodeExpiresAt).HasColumnName("code_expires_at");
        b.Property(x => x.CodeAttempts).HasColumnName("code_attempts");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AlertFlowConfiguration : IEntityTypeConfiguration<AlertFlow>
{
    public void Configure(EntityTypeBuilder<AlertFlow> b)
    {
        b.ToTable("alert_flows");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.Triggers).HasColumnName("triggers");
        b.Property(x => x.MinPriority).HasColumnName("min_priority").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.ProductIds).HasColumnName("product_ids");
        b.Property(x => x.TeamIds).HasColumnName("team_ids");
        b.Property(x => x.OnlyKev).HasColumnName("only_kev");
        b.Property(x => x.Actions).HasColumnName("actions").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<List<FlowAction>>(v, JsonSerializerOptions.Web) ?? new List<FlowAction>(),
            new ValueComparer<IReadOnlyList<FlowAction>>((x, y) => ReferenceEquals(x, y), v => v.Count, v => v));
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => x.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FlowRunConfiguration : IEntityTypeConfiguration<FlowRun>
{
    public void Configure(EntityTypeBuilder<FlowRun> b)
    {
        b.ToTable("alert_flow_runs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        // The history stays when the flow is removed, so there is no foreign key.
        b.Property(x => x.FlowId).HasColumnName("flow_id");
        b.Property(x => x.FlowName).HasColumnName("flow_name").HasMaxLength(100);
        b.Property(x => x.EventId).HasColumnName("event_id");
        b.Property(x => x.AlertId).HasColumnName("alert_id");
        b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(30);
        b.Property(x => x.At).HasColumnName("at");
        b.Property(x => x.Results).HasColumnName("results").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<List<FlowResult>>(v, JsonSerializerOptions.Web) ?? new List<FlowResult>(),
            new ValueComparer<IReadOnlyList<FlowResult>>((x, y) => ReferenceEquals(x, y), v => v.Count, v => v));
        b.HasIndex(x => new { x.TenantId, x.EventId, x.FlowId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.FlowId, x.At });
        b.HasOne<SecurityAlert>().WithMany().HasForeignKey(x => new { x.TenantId, x.AlertId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResponseTargetsConfiguration : IEntityTypeConfiguration<ResponseTargets>
{
    public void Configure(EntityTypeBuilder<ResponseTargets> b)
    {
        b.ToTable("response_targets");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Targets).HasColumnName("targets").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<List<ResponseTarget>>(v, JsonSerializerOptions.Web) ?? new List<ResponseTarget>(),
            new ValueComparer<IReadOnlyList<ResponseTarget>>((x, y) => ReferenceEquals(x, y), v => v.Count, v => v));
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasOne<Tenant>().WithOne().HasForeignKey<ResponseTargets>(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public void Configure(EntityTypeBuilder<Team> b)
    {
        b.ToTable("teams", t => t.HasCheckConstraint("ck_teams_shift", "shift_days BETWEEN 1 AND 28"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
        b.Property(x => x.LeadId).HasColumnName("lead_id");
        b.Property(x => x.MemberIds).HasColumnName("member_ids");
        b.Property(x => x.ProductIds).HasColumnName("product_ids");
        b.Property(x => x.Rotation).HasColumnName("rotation");
        b.Property(x => x.ShiftDays).HasColumnName("shift_days");
        b.Property(x => x.RotationStart).HasColumnName("rotation_start");
        b.Property(x => x.HandoverTime).HasColumnName("handover_time").HasMaxLength(5);
        b.Property(x => x.TimeZone).HasColumnName("time_zone").HasMaxLength(60);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

internal sealed class TeamSubstituteConfiguration : IEntityTypeConfiguration<TeamSubstitute>
{
    public void Configure(EntityTypeBuilder<TeamSubstitute> b)
    {
        b.ToTable("team_substitutes", t => t.HasCheckConstraint("ck_team_substitutes_time", "\"from\" < \"to\""));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.TeamId).HasColumnName("team_id");
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.From).HasColumnName("from");
        b.Property(x => x.To).HasColumnName("to");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.TeamId, x.To });
        b.HasOne<Team>().WithMany().HasForeignKey(x => new { x.TenantId, x.TeamId }).HasPrincipalKey(t => new { t.TenantId, t.Id }).OnDelete(DeleteBehavior.Cascade);
    }
}
