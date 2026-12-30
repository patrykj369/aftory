// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Upgrades;

/// <summary>"This installation uses that one": two installations of one customer (FR-121, PSCP-188, docs/115 §7).</summary>
public sealed class InstallationLink : ITenantOwned
{
    public const int MaxPerInstallation = 50;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid InstallationId { get; init; }
    public Guid UsesInstallationId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
}

public static class InstallationLinks
{
    /// <summary>The installations that come back to themselves through the links: each of them waits for another one.</summary>
    public static IReadOnlySet<Guid> InCycle(IEnumerable<(Guid From, Guid To)> links)
    {
        var next = links.ToLookup(l => l.From, l => l.To);
        var found = new HashSet<Guid>();
        foreach (var start in next.Select(g => g.Key))
        {
            var seen = new HashSet<Guid>();
            var queue = new Queue<Guid>(next[start]);
            while (queue.TryDequeue(out var at))
            {
                if (at == start)
                {
                    found.Add(start);
                    break;
                }

                if (seen.Add(at))
                {
                    foreach (var to in next[at])
                    {
                        queue.Enqueue(to);
                    }
                }
            }
        }

        return found;
    }
}
