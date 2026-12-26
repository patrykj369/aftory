// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class WebhookEndpointConfiguration : IEntityTypeConfiguration<WebhookEndpoint>
{
    public void Configure(EntityTypeBuilder<WebhookEndpoint> b)
    {
        b.ToTable("webhook_endpoints");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.UrlProtected).HasColumnName("url_protected");
        b.Property(x => x.UrlHint).HasColumnName("url_hint").HasMaxLength(300);
        b.Property(x => x.Host).HasColumnName("host").HasMaxLength(255);
        b.Property(x => x.Port).HasColumnName("port");
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(20).HasConversion(SnakeEnum.Converter<WebhookFormat>());
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(5);
        b.Property(x => x.Topics).HasColumnName("topics");
        b.Property(x => x.SecretProtected).HasColumnName("secret_protected");
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.Property(x => x.SecretRotatedAt).HasColumnName("secret_rotated_at");
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }
}

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> b)
    {
        b.ToTable("webhook_deliveries");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.EndpointId).HasColumnName("endpoint_id");
        b.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(40);
        b.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<WebhookDeliveryStatus>());
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at");
        b.Property(x => x.LastStatusCode).HasColumnName("last_status_code");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        b.HasIndex(x => new { x.TenantId, x.EndpointId, x.CreatedAt });
        // Removing an endpoint removes its delivery log with it; the audit keeps that the endpoint existed.
        b.HasOne<WebhookEndpoint>().WithMany().HasForeignKey(x => new { x.TenantId, x.EndpointId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id }).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WebhookSignalConfiguration : IEntityTypeConfiguration<WebhookSignal>
{
    public void Configure(EntityTypeBuilder<WebhookSignal> b)
    {
        b.ToTable("webhook_signals");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Topic).HasColumnName("topic").HasMaxLength(30);
        b.Property(x => x.Key).HasColumnName("key").HasMaxLength(300);
        b.Property(x => x.RaisedAt).HasColumnName("raised_at");
        b.Property(x => x.ClearedAt).HasColumnName("cleared_at");
        // One active signal per condition; a condition that comes back after clearing is a new row.
        b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique().HasFilter("cleared_at IS NULL");
    }
}

internal sealed class OrganisationMailboxConfiguration : IEntityTypeConfiguration<OrganisationMailbox>
{
    public void Configure(EntityTypeBuilder<OrganisationMailbox> b)
    {
        b.ToTable("organisation_mailboxes", t =>
        {
            t.HasCheckConstraint("ck_organisation_mailboxes_port", "port BETWEEN 1 AND 65535");
            // A password never travels unencrypted (PSCP-158).
            t.HasCheckConstraint("ck_organisation_mailboxes_password", "password_protected IS NULL OR (start_tls AND user_name IS NOT NULL)");
        });
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Host).HasColumnName("host").HasMaxLength(253);
        b.Property(x => x.Port).HasColumnName("port");
        b.Property(x => x.StartTls).HasColumnName("start_tls");
        b.Property(x => x.UserName).HasColumnName("user_name").HasMaxLength(254);
        b.Property(x => x.PasswordProtected).HasColumnName("password_protected").HasMaxLength(4000);
        b.Property(x => x.FromAddress).HasColumnName("from_address").HasMaxLength(254);
        b.Property(x => x.FromName).HasColumnName("from_name").HasMaxLength(100);
        b.Property(x => x.ReplyTo).HasColumnName("reply_to").HasMaxLength(254);
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
