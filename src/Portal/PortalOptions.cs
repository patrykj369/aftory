// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Portal;

/// <summary>Settings of the customer portal (section <c>Portal</c>, docs/84 §6).</summary>
internal sealed class PortalOptions
{
    public const int MinTokenLength = 32;

    /// <summary>What Aftory shows to put and remove snapshots; the same value as there.</summary>
    public string Token { get; init; } = "";

    public string DataPath { get; init; } = "/data";

    /// <summary>The page every visitor gets, one self-contained file. Empty: the one built into the image.</summary>
    public string PagePath { get; init; } = "";

    public long MaxSnapshotBytes { get; init; } = 64 * 1024 * 1024;

    /// <summary>Requests for snapshots per client address (IPv6: per /64) and minute.</summary>
    public int RequestsPerAddressPerMinute { get; init; } = 60;

    /// <summary>Take the client address from X-Forwarded-For. Only behind a proxy that sets it itself.</summary>
    public bool TrustForwardedHeaders { get; init; }

    public PortalOptions Validated() =>
        Token.Length >= MinTokenLength && !Token.Any(c => c is <= ' ' or > '~')
            ? this
            : throw new InvalidOperationException($"Portal:Token must have at least {MinTokenLength} printable characters (docs/84 §6).");
}
