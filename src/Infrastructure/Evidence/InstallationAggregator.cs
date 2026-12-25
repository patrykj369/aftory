// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.InstalledBase;

namespace Aftory.Infrastructure.Evidence;

/// <summary>The state of one vulnerability for a whole installation (docs/05 §4.4).</summary>
public enum InstallationState
{
    Affected = 1,
    Fixed,
    NotAffected,
    Partial,
    Conflict,
    Unknown,
    Stale,
    Pending,
    OutOfScope,
}

/// <summary>Why a gap exists: one missing piece of information, never a remediation task (FR-050).</summary>
public static class GapReasons
{
    public const string RuntimeObservationMissing = "runtime_observation_missing";
    public const string ReleaseNotRecognised = "release_not_recognised";
    public const string ObservationStale = "observation_stale";
    public const string ObservationInvalidated = "observation_invalidated";
    public const string EvidenceConflict = "evidence_conflict";
    public const string EvidenceNeedsReview = "evidence_needs_review";
    public const string AssessmentMissing = "assessment_missing";
    public const string AssessmentUnknown = "assessment_unknown";
    /// <summary>Identifiers confirmed as one vulnerability carry different approved assessments of the release (ADR-038).</summary>
    public const string AssessmentsDisagree = "assessments_disagree";
    public const string TopologyUnconfirmed = "topology_unconfirmed";
    public const string TopologyExpired = "topology_expired";
    public const string TopologyIncomplete = "topology_incomplete";
}

/// <summary>What would close a gap. The planner (PSCP-031) matches actions against these.</summary>
public static class GapResolutions
{
    public const string MeasureRuntime = "measure_runtime";
    public const string RestartAndMeasure = "restart_and_measure";
    public const string RegisterOrIdentifyRelease = "register_or_identify_release";
    public const string ApproveAssessment = "approve_assessment";
    public const string ReviseAssessment = "revise_assessment";
    public const string ConfirmTopology = "confirm_topology";
}

/// <summary>One node's part in the installation: its evidence and the vulnerability state derived from it.</summary>
public sealed record NodeVerdict(Guid NodeId, NodeEngineResult Evidence, OperationalState State, string Reason, Guid? AssessmentId);

/// <summary>
/// An atomic gap. <c>NodeId</c> is null for a gap of the whole topology. The id is derived from the vulnerability,
/// installation, node and reason, so the same gap keeps its id across reads and a plan can refer to it.
/// </summary>
public sealed record Gap(Guid Id, Guid InstallationId, Guid? NodeId, string Reason, string Resolution, Guid? ReleaseId);

public sealed record InstallationResult(
    InstallationState State,
    string Reason,
    DateTimeOffset? ValidUntil,
    IReadOnlyList<Gap> Gaps,
    IReadOnlyList<Guid> Inputs);

/// <summary>
/// Aggregates node verdicts into the state of an installation for one vulnerability (FR-033) and lists every gap
/// (FR-050). Deterministic: the same verdicts and topology give the same result and the same gap ids.
/// </summary>
public static class InstallationAggregator
{
    public const string Algorithm = "installation-aggregation-v1";

    /// <summary>When an unresolved node decides the installation, the more serious state wins: conflict, unknown, stale, pending.</summary>
    private static readonly OperationalState[] UnresolvedOrder =
        [OperationalState.Conflict, OperationalState.Unknown, OperationalState.Stale, OperationalState.Pending];

    public static InstallationResult Aggregate(Guid vulnerabilityId, Guid installationId, bool decommissioned, TopologyAssessment topology,
        DateTimeOffset? topologyValidUntil, IReadOnlyList<NodeVerdict> nodes)
    {
        if (decommissioned)
        {
            return new(InstallationState.OutOfScope, "installation_decommissioned", null, [], []);
        }

        var inScope = nodes.Where(n => n.State != OperationalState.OutOfScope).OrderBy(n => n.NodeId).ToList();
        var inputs = inScope.SelectMany(n => n.Evidence.Inputs).Distinct().ToList();
        var gaps = TopologyGaps(vulnerabilityId, installationId, topology)
            .Concat(inScope.Select(n => NodeGap(vulnerabilityId, installationId, n)).OfType<Gap>())
            .ToList();

        // A known affected node makes the installation affected, whatever else is missing; the other gaps stay visible.
        if (inScope.Any(n => n.State == OperationalState.Affected))
        {
            return new(InstallationState.Affected, "node_affected", null, gaps, inputs);
        }

        // Without a confirmed, current, complete scope nothing can be confirmed for the whole installation (FR-022).
        if (topology.BlocksFixConfirmation)
        {
            return new(InstallationState.Partial, TopologyReason(topology.State), null, gaps, inputs);
        }

        if (inScope.Count == 0)
        {
            return new(InstallationState.Unknown, "no_nodes_in_scope", null, gaps, inputs);
        }

        foreach (var state in UnresolvedOrder)
        {
            if (inScope.Any(n => n.State == state))
            {
                return new(ToInstallation(state), "node_" + Persistence.Configurations.SnakeEnumPublic.ToWire(state), null, gaps, inputs);
            }
        }

        // Every node in scope is fixed or not affected: the result holds until the first node's evidence or the scope lapses.
        var validUntil = inScope.Select(n => n.Evidence.ValidUntil).Append(topologyValidUntil).Where(v => v is not null).Min();
        return inScope.Any(n => n.State == OperationalState.Fixed)
            ? new(InstallationState.Fixed, "all_nodes_resolved", validUntil, gaps, inputs)
            : new(InstallationState.NotAffected, "all_nodes_resolved", validUntil, gaps, inputs);
    }

    /// <summary>The gap a node leaves, or null when its state is decided (affected, fixed, not affected).</summary>
    public static Gap? NodeGap(Guid vulnerabilityId, Guid installationId, NodeVerdict node)
    {
        if (node.State is OperationalState.Affected or OperationalState.Fixed or OperationalState.NotAffected or OperationalState.OutOfScope)
        {
            return null;
        }

        (string Reason, string Resolution)? gap = node.Reason switch
        {
            "no_runtime_observation" => (GapReasons.RuntimeObservationMissing, GapResolutions.MeasureRuntime),
            "release_not_recognised" => (GapReasons.ReleaseNotRecognised, GapResolutions.RegisterOrIdentifyRelease),
            "evidence_stale" => (GapReasons.ObservationStale, GapResolutions.MeasureRuntime),
            "evidence_invalidated" => (GapReasons.ObservationInvalidated, GapResolutions.MeasureRuntime),
            "evidence_conflict" => (GapReasons.EvidenceConflict, GapResolutions.MeasureRuntime),
            "evidence_needs_review" => (GapReasons.EvidenceNeedsReview, GapResolutions.RestartAndMeasure),
            "no_approved_assessment" => (GapReasons.AssessmentMissing, GapResolutions.ApproveAssessment),
            "assessment_unknown" => (GapReasons.AssessmentUnknown, GapResolutions.ReviseAssessment),
            "assessments_disagree" => (GapReasons.AssessmentsDisagree, GapResolutions.ReviseAssessment),
            _ => null,
        };
        if (gap is null)
        {
            throw new InvalidOperationException($"No gap is defined for node reason '{node.Reason}'.");
        }

        var release = gap.Value.Reason is GapReasons.AssessmentMissing or GapReasons.AssessmentUnknown or GapReasons.AssessmentsDisagree ? node.Evidence.ReleaseId : null;
        return new Gap(GapId(vulnerabilityId, installationId, node.NodeId, gap.Value.Reason), installationId, node.NodeId, gap.Value.Reason,
            gap.Value.Resolution, release);
    }

    /// <summary>
    /// An incomplete scope gives one gap per node missing from the confirmation; an unconfirmed or expired scope, or
    /// one with no node left, gives a single gap for the whole topology.
    /// </summary>
    public static IEnumerable<Gap> TopologyGaps(Guid vulnerabilityId, Guid installationId, TopologyAssessment topology)
    {
        switch (topology.State)
        {
            case TopologyState.Confirmed:
                yield break;
            case TopologyState.Incomplete when topology.MissingNodeIds.Count > 0:
                foreach (var node in topology.MissingNodeIds.Order())
                {
                    yield return new Gap(GapId(vulnerabilityId, installationId, node, GapReasons.TopologyIncomplete), installationId, node,
                        GapReasons.TopologyIncomplete, GapResolutions.ConfirmTopology, null);
                }

                yield break;
            default:
                var reason = TopologyReason(topology.State);
                yield return new Gap(GapId(vulnerabilityId, installationId, null, reason), installationId, null, reason, GapResolutions.ConfirmTopology, null);
                yield break;
        }
    }

    /// <summary>A name-based id (RFC 9562 version 8) from SHA-256, stable for the same gap.</summary>
    public static Guid GapId(Guid vulnerabilityId, Guid installationId, Guid? nodeId, string reason)
    {
        var key = $"gap|{vulnerabilityId:N}|{installationId:N}|{(nodeId is { } n ? n.ToString("N") : "-")}|{reason}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    private static string TopologyReason(TopologyState state) => state switch
    {
        TopologyState.Unconfirmed => GapReasons.TopologyUnconfirmed,
        TopologyState.Expired => GapReasons.TopologyExpired,
        _ => GapReasons.TopologyIncomplete,
    };

    private static InstallationState ToInstallation(OperationalState state) => state switch
    {
        OperationalState.Conflict => InstallationState.Conflict,
        OperationalState.Unknown => InstallationState.Unknown,
        OperationalState.Stale => InstallationState.Stale,
        _ => InstallationState.Pending,
    };
}
