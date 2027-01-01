// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Communications;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Security notices to customers (PSCP-092, docs/70). Revision texts and recipient lists are stored as text, not jsonb,
// so the bytes the hash of an approval covers are the bytes kept.

internal sealed class CustomerSecurityContactConfiguration : IEntityTypeConfiguration<CustomerSecurityContact>
{
    public void Configure(EntityTypeBuilder<CustomerSecurityContact> b)
    {
        b.ToTable("customer_security_contacts");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(200);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Role).HasColumnName("role").HasMaxLength(20);
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
        b.Property(x => x.AddressProtected).HasColumnName("address_protected");
        b.Property(x => x.Hint).HasColumnName("hint").HasMaxLength(100);
        b.Property(x => x.AddressHash).HasColumnName("address_hash").HasMaxLength(64);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CustomerContactStatus>());
        b.Property(x => x.VerifiedAt).HasColumnName("verified_at");
        b.Property(x => x.VerifiedBy).HasColumnName("verified_by");
        b.Property(x => x.VerificationNote).HasColumnName("verification_note").HasMaxLength(500);
        b.Property(x => x.StatusNote).HasColumnName("status_note").HasMaxLength(500);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.AddressHash }).IsUnique().HasFilter("status <> 'removed'");
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.ExternalId }).IsUnique().HasFilter("external_id IS NOT NULL");
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerCommunicationConfiguration : IEntityTypeConfiguration<CustomerCommunication>
{
    public void Configure(EntityTypeBuilder<CustomerCommunication> b)
    {
        b.ToTable("customer_communications", t => t.HasCheckConstraint("ck_customer_communications_subject", "num_nonnulls(vulnerability_id, known_issue_id) = 1"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.KnownIssueId).HasColumnName("known_issue_id");
        b.Ignore(x => x.Subject);
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CommunicationState>());
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Origin).HasColumnName("origin").HasMaxLength(20);
        b.Property(x => x.Priority).HasColumnName("priority").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.ApprovedRevision).HasColumnName("approved_revision");
        b.Property(x => x.ApprovedSha256).HasColumnName("approved_sha256").HasMaxLength(64);
        b.Property(x => x.ApprovedFingerprint).HasColumnName("approved_fingerprint").HasMaxLength(64);
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.SentRevision).HasColumnName("sent_revision");
        b.Property(x => x.SentBy).HasColumnName("sent_by");
        b.Property(x => x.SendRequestedAt).HasColumnName("send_requested_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        // One logical notice per product and vulnerability or known issue; later messages are its revisions (docs/64 §4).
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.VulnerabilityId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.KnownIssueId }).IsUnique().HasFilter("known_issue_id IS NOT NULL").HasDatabaseName("ux_customer_communications_issue");
        b.HasIndex(x => new { x.TenantId, x.State });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.KnownIssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommunicationRevisionConfiguration : IEntityTypeConfiguration<CommunicationRevision>
{
    public void Configure(EntityTypeBuilder<CommunicationRevision> b)
    {
        b.ToTable("communication_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CommunicationId).HasColumnName("communication_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20);
        b.Property(x => x.Content).HasColumnName("content");
        b.Property(x => x.Overrides).HasColumnName("overrides");
        b.Property(x => x.Recipients).HasColumnName("recipients");
        b.Property(x => x.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64);
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.TemplateText).HasColumnName("template_text");
        b.Property(x => x.Author).HasColumnName("author");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => new { x.TenantId, x.CommunicationId, x.Number }).IsUnique();
        b.HasOne<CustomerCommunication>().WithMany().HasForeignKey(x => new { x.TenantId, x.CommunicationId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommunicationEventConfiguration : IEntityTypeConfiguration<CommunicationEvent>
{
    public void Configure(EntityTypeBuilder<CommunicationEvent> b)
    {
        b.ToTable("communication_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CommunicationId).HasColumnName("communication_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(40);
        b.Property(x => x.Actor).HasColumnName("actor");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.At).HasColumnName("at");
        b.HasIndex(x => new { x.TenantId, x.CommunicationId, x.At });
        b.HasOne<CustomerCommunication>().WithMany().HasForeignKey(x => new { x.TenantId, x.CommunicationId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommunicationDeliveryConfiguration : IEntityTypeConfiguration<CommunicationDelivery>
{
    public void Configure(EntityTypeBuilder<CommunicationDelivery> b)
    {
        b.ToTable("communication_deliveries");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CommunicationId).HasColumnName("communication_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.ContactId).HasColumnName("contact_id");
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CommunicationDeliveryStatus>());
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.Round).HasColumnName("round");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.RequestedBy).HasColumnName("requested_by");
        b.Property(x => x.SentAt).HasColumnName("sent_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(300);
        // One email per sent revision and contact: a replayed send order cannot write to anyone twice.
        b.HasIndex(x => new { x.TenantId, x.CommunicationId, x.Revision, x.ContactId }).IsUnique();
        b.HasOne<CustomerCommunication>().WithMany().HasForeignKey(x => new { x.TenantId, x.CommunicationId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CustomerSecurityContact>().WithMany().HasForeignKey(x => new { x.TenantId, x.ContactId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommunicationSettingsConfiguration : IEntityTypeConfiguration<CommunicationSettings>
{
    public void Configure(EntityTypeBuilder<CommunicationSettings> b)
    {
        b.ToTable("communication_settings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SenderIds).HasColumnName("sender_ids");
        b.Property(x => x.TwoPersonApproval).HasColumnName("two_person_approval");
        b.Property(x => x.AutoPropose).HasColumnName("auto_propose");
        b.Property(x => x.ProposeFrom).HasColumnName("propose_from").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AlertPriority>());
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
    }
}
