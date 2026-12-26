// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Notifications;

/// <summary>
/// The mailbox an organisation sends its messages from (PSCP-158, docs/106): invitations, password links, alerts and
/// notices to customers. One per organisation; without it the installation's own mail server is used, when there is one.
/// </summary>
public sealed class OrganisationMailbox : ITenantOwned
{
    /// <summary>
    /// Ports a mail server takes messages on. Nothing else can be reached through these settings, so they are no way to
    /// look around the server's network.
    /// </summary>
    public static readonly IReadOnlyList<int> Ports = [587, 25, 2525];

    public Guid TenantId { get; init; }
    public required string Host { get; set; }
    public int Port { get; set; }

    /// <summary>STARTTLS before anything is sent. Off only for a server that asks for no password.</summary>
    public bool StartTls { get; set; }

    public string? UserName { get; set; }

    /// <summary>Encrypted; never leaves the server, not even back to the administrator.</summary>
    public string? PasswordProtected { get; set; }

    public required string FromAddress { get; set; }
    public string? FromName { get; set; }
    public string? ReplyTo { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
