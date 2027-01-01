// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// The AI gateway (PSCP-093, docs/71). Tasks keep references and the validated answer as text; no prompt, no raw answer.

internal sealed class AiSettingsConfiguration : IEntityTypeConfiguration<AiSettings>
{
    public void Configure(EntityTypeBuilder<AiSettings> b)
    {
        b.ToTable("ai_settings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AiMode>());
        b.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(40);
        b.Property(x => x.Features).HasColumnName("features");
        b.Property(x => x.FeatureProviders).HasColumnName("feature_providers").HasColumnType("jsonb")
            .HasConversion(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
                v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, JsonSerializerOptions.Web) ?? new Dictionary<string, string>(),
                new ValueComparer<Dictionary<string, string>>((a, c) => JsonSerializer.Serialize(a, JsonSerializerOptions.Web) == JsonSerializer.Serialize(c, JsonSerializerOptions.Web),
                    v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web).GetHashCode(StringComparison.Ordinal), v => new Dictionary<string, string>(v)));
        b.Property(x => x.Consents).HasColumnName("consents").HasColumnType("jsonb")
            .HasConversion(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
                v => JsonSerializer.Deserialize<List<AiConsent>>(v, JsonSerializerOptions.Web) ?? new List<AiConsent>(),
                new ValueComparer<List<AiConsent>>((a, c) => JsonSerializer.Serialize(a, JsonSerializerOptions.Web) == JsonSerializer.Serialize(c, JsonSerializerOptions.Web),
                    v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web).GetHashCode(StringComparison.Ordinal), v => v.ToList()));
        b.Property(x => x.TasksPerDay).HasColumnName("tasks_per_day");
        b.Property(x => x.TokensPerMonth).HasColumnName("tokens_per_month");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
    }
}

/// <summary>Whether an outside AI assistant may read the organisation's data (PSCP-168, docs/111).</summary>
internal sealed class AssistantAccessConfiguration : IEntityTypeConfiguration<AssistantAccess>
{
    public void Configure(EntityTypeBuilder<AssistantAccess> b)
    {
        b.ToTable("assistant_access");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AssistantMode>());
        b.Property(x => x.NameKey).HasColumnName("name_key").HasMaxLength(64);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AiTaskConfiguration : IEntityTypeConfiguration<AiTask>
{
    public void Configure(EntityTypeBuilder<AiTask> b)
    {
        b.ToTable("ai_tasks");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.RequestedBy).HasColumnName("requested_by");
        b.Property(x => x.Feature).HasColumnName("feature").HasMaxLength(60);
        b.Property(x => x.FeatureVersion).HasColumnName("feature_version");
        b.Property(x => x.Refs).HasColumnName("refs").HasMaxLength(2000);
        b.Property(x => x.SettingsRevision).HasColumnName("settings_revision");
        b.Property(x => x.ProductIds).HasColumnName("product_ids");
        b.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(40);
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AiTaskState>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(40);
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.MaxAttempts).HasColumnName("max_attempts");
        b.Property(x => x.RunAfter).HasColumnName("run_after");
        b.Property(x => x.LeaseOwner).HasColumnName("lease_owner").HasMaxLength(100);
        b.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
        b.Property(x => x.Result).HasColumnName("result");
        b.Property(x => x.ContextSha256).HasColumnName("context_sha256").HasMaxLength(64);
        b.Property(x => x.DataAsOf).HasColumnName("data_as_of");
        b.Property(x => x.Model).HasColumnName("model").HasMaxLength(200);
        b.Property(x => x.InputTokens).HasColumnName("input_tokens");
        b.Property(x => x.OutputTokens).HasColumnName("output_tokens");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.FinishedAt).HasColumnName("finished_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(100);
        b.HasIndex(x => new { x.State, x.RunAfter });
        b.HasIndex(x => new { x.TenantId, x.RequestedBy, x.CreatedAt });
        b.HasIndex(x => x.ExpiresAt);
    }
}

internal sealed class AiProfileConfiguration : IEntityTypeConfiguration<AiProfile>
{
    public void Configure(EntityTypeBuilder<AiProfile> b)
    {
        b.ToTable("ai_profiles");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(30);
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(30);
        b.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(300);
        b.Property(x => x.Model).HasColumnName("model").HasMaxLength(200);
        b.Property(x => x.ApiVersion).HasColumnName("api_version").HasMaxLength(40);
        b.Property(x => x.KeyProtected).HasColumnName("key_protected");
        b.Property(x => x.KeyUpdatedAt).HasColumnName("key_updated_at");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

internal sealed class AiUsageConfiguration : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> b)
    {
        b.ToTable("ai_usage");
        b.HasKey(x => new { x.TenantId, x.Month, x.Provider });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Month).HasColumnName("month");
        b.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(40);
        b.Property(x => x.Calls).HasColumnName("calls");
        b.Property(x => x.InputTokens).HasColumnName("input_tokens");
        b.Property(x => x.OutputTokens).HasColumnName("output_tokens");
        b.Property(x => x.EstimatedTokens).HasColumnName("estimated_tokens");
    }
}
