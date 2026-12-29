// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Ai;

/// <summary>
/// Whether an outside AI assistant may read the organisation's data (PSCP-168, docs/111, ADR-045). What it reads leaves
/// Aftory for whoever runs that assistant, so an Administrator decides and nothing is open without them.
/// </summary>
public enum AssistantMode
{
    Off = 1,

    /// <summary>States, counts, versions and identifiers of vulnerabilities; customers, installations, servers, products and campaigns only as codes.</summary>
    NamesHidden = 2,

    /// <summary>The same with the names.</summary>
    NamesShown = 3,
}

/// <summary>The organisation's choice. A missing row means <see cref="AssistantMode.Off"/>.</summary>
public sealed class AssistantAccess : ITenantOwned
{
    public Guid TenantId { get; init; }
    public AssistantMode Mode { get; set; } = AssistantMode.Off;

    /// <summary>Random, never shown: turns a name into a code nobody can work back from by guessing names.</summary>
    public required string NameKey { get; init; }

    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
