// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Nodes;
using Aftory.Observation;

namespace Aftory.Measure;

/// <summary>The operator measurement's runtime event (docs/39): the shared observation (docs/06 §4) with method <see cref="Method"/>.</summary>
public static class RuntimeMeasurement
{
    public const string Method = "operator-process-memory-v1";

    public static IReadOnlyList<MeasuredArtifact> Artifacts(ProcessSnapshot snapshot, string? applicationDirectory) =>
        RuntimeObservation.Artifacts(snapshot, applicationDirectory);

    public static JsonObject Event(ProcessSnapshot snapshot, MeasurementTarget target, IReadOnlyList<MeasuredArtifact> artifacts, DateTimeOffset observedAt) =>
        RuntimeObservation.Event(snapshot, target, artifacts, observedAt, Method, "measure");

    /// <summary>The same measurement as an offline-runtime event, for a server that cannot reach Aftory (docs/60).</summary>
    public static JsonObject OfflineEvent(ProcessSnapshot snapshot, MeasurementTarget target, IReadOnlyList<MeasuredArtifact> artifacts,
        DateTimeOffset observedAt)
    {
        var evt = RuntimeObservation.Event(snapshot, target, artifacts, observedAt, Method, "offline");
        evt["kind"] = OfflineSigning.OfflineKind;
        return evt;
    }

    public static string EventId(string node, DateTimeOffset started, DateTimeOffset observed) => RuntimeObservation.EventId("measure", node, started, observed);
}
