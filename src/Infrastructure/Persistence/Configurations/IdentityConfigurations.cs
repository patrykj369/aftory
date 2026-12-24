// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("tenants");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(64);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => x.Slug).IsUnique();
    }
}

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("users");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Issuer).HasColumnName("issuer").HasMaxLength(500);
        b.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(255);
        b.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
        b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(200);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
        b.Property(x => x.IdpGroups).HasColumnName("idp_groups").HasDefaultValueSql("'{}'::text[]");
        b.Property(x => x.ReleaseNotesSeen).HasColumnName("release_notes_seen").HasMaxLength(64);
        b.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
    }
}

internal sealed class MembershipConfiguration : IEntityTypeConfiguration<Membership>
{
    public void Configure(EntityTypeBuilder<Membership> b)
    {
        b.ToTable("memberships");
        // tenant_id leads every key and index of tenant data (ADR-007).
        b.HasKey(x => new { x.TenantId, x.UserId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.UserId).HasColumnName("user_id");
        b.Property(x => x.Roles).HasColumnName("roles");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.Source).HasColumnName("source").HasDefaultValue(MembershipSource.Invitation)
            // The default only filled old rows; every insert writes the value, so EF must not guess (and warn) about 0.
            .HasSentinel((MembershipSource)(-1));
        b.HasIndex(x => x.UserId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_memberships_roles", "roles > 0 AND roles < 16");
            t.HasCheckConstraint("ck_memberships_source", "source IN (1, 2)");
        });
    }
}

/// <summary>
/// IdP group mapping revisions (PSCP-080). The rules are one document per revision, stored as jsonb; the database rejects
/// any change or delete of a row (append-only), so the history of who could get which role is kept.
/// </summary>
internal sealed class IdpRoleMappingConfiguration : IEntityTypeConfiguration<IdpRoleMapping>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<IdpRoleMapping> b)
    {
        b.ToTable("idp_role_mappings");
        b.HasKey(x => new { x.TenantId, x.Revision });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Issuer).HasColumnName("issuer").HasMaxLength(500);
        b.Property(x => x.Rules).HasColumnName("rules").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<IdpRoleRule>>(v, Json) ?? new List<IdpRoleRule>(),
            new ValueComparer<List<IdpRoleRule>>(
                (a, c) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(c, Json),
                v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
                v => JsonSerializer.Deserialize<List<IdpRoleRule>>(JsonSerializer.Serialize(v, Json), Json)!));
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => x.Issuer);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_idp_role_mappings_revision", "revision >= 1"));
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> b)
    {
        b.ToTable("invitations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
        b.Property(x => x.Roles).HasColumnName("roles");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(200);
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        b.Property(x => x.AcceptedBy).HasColumnName("accepted_by");
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_invitations_roles", "roles > 0 AND roles < 16"));
    }
}

internal sealed class DataProtectionKeyConfiguration : IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<DataProtectionKey> b)
    {
        b.ToTable("data_protection_keys");
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FriendlyName).HasColumnName("friendly_name");
        b.Property(x => x.Xml).HasColumnName("xml");
    }
}
