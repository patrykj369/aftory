// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Time;

/// <summary>
/// The only source of "now" for domain rules. Evidence validity, TTL and expiry are
/// evaluated against this clock so tests can control time (AGENTS.md: kontrolowany zegar).
/// </summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
