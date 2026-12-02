// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>FR-041/070: the ingest checks events against the contract schema itself (T-SEC-05 for malformed input).</summary>
public class IngestEventTests
{
    private static readonly IngestEventValidator Validator = new();

    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "events", name);

    public static TheoryData<string> ValidFixtures() => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "events"), "ingest-*.json").Select(f => Path.GetFileName(f))];

    public static TheoryData<string> InvalidFixtures() => [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "events"), "event-*.json").Select(f => Path.GetFileName(f))];

    internal static JsonObject Runtime() => new()
    {
        ["schemaVersion"] = 1,
        ["eventId"] = "demo-runtime-001",
        ["kind"] = "runtime",
        ["installationExternalId"] = "lab-install-01",
        ["nodeExternalId"] = "lab-node-A",
        ["observedAt"] = "2026-11-28T12:00:00Z",
        ["processStartedAt"] = "2026-11-28T11:58:00Z",
        ["claimedReleaseExternalId"] = "build-43-001",
        ["method"] = "application-runtime-manifest-v1",
        ["artifacts"] = new JsonArray(new JsonObject
        {
            ["name"] = "Demo.Api.dll",
            ["algorithm"] = "sha256",
            ["digest"] = new string('c', 64),
        }),
    };

    private static Task<(IngestEvent? Event, IReadOnlyList<Infrastructure.Products.SbomIssue> Issues)> Parse(string json) =>
        Validator.ParseAsync(Encoding.UTF8.GetBytes(json), CancellationToken.None);

    [Theory]
    [MemberData(nameof(ValidFixtures))]
    public async Task Contract_valid_fixtures_are_accepted(string name)
    {
        var (evt, issues) = await Parse(File.ReadAllText(FixturePath(name)));

        Assert.Empty(issues);
        Assert.NotNull(evt);
        Assert.Matches("^[0-9a-f]{64}$", evt.ContentHash);
    }

    [Theory]
    [MemberData(nameof(InvalidFixtures))]
    public async Task Contract_invalid_fixtures_are_rejected(string name)
    {
        var (evt, issues) = await Parse(File.ReadAllText(FixturePath(name)));

        Assert.Null(evt);
        Assert.NotEmpty(issues);
    }

    [Fact]
    public async Task Runtime_example_is_parsed_with_times_in_utc()
    {
        var doc = Runtime();
        doc["observedAt"] = "2026-11-28T13:00:00+01:00";

        var (evt, issues) = await Parse(doc.ToJsonString());

        Assert.Empty(issues);
        Assert.Equal("runtime", evt!.Kind);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero), evt.ObservedAt);
        Assert.Equal(TimeSpan.Zero, evt.ObservedAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 11, 58, 0, TimeSpan.Zero), evt.ProcessStartedAt);
        Assert.Equal("application-runtime-manifest-v1", evt.Method);
    }

    [Fact]
    public async Task Hash_ignores_property_order_and_whitespace_but_not_values()
    {
        var a = await Parse(Runtime().ToJsonString());
        var reordered = new JsonObject(Runtime().Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var b = await Parse(reordered.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var changed = Runtime();
        changed["observedAt"] = "2026-11-28T12:00:01Z";
        var c = await Parse(changed.ToJsonString());

        Assert.Equal(a.Event!.ContentHash, b.Event!.ContentHash);
        Assert.NotEqual(a.Event.ContentHash, c.Event!.ContentHash);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{}")]
    public async Task Malformed_bodies_are_rejected_with_issues(string body)
    {
        var (evt, issues) = await Parse(body);

        Assert.Null(evt);
        Assert.NotEmpty(issues);
    }

    [Theory]
    [InlineData("sourceId")]
    [InlineData("tenantId")]
    [InlineData("verified")]
    [InlineData("receivedAt")]
    public async Task Server_owned_fields_are_refused(string field)
    {
        var doc = Runtime();
        doc[field] = "x";

        var (evt, issues) = await Parse(doc.ToJsonString());

        Assert.Null(evt);
        Assert.Contains(issues, i => i.Path == field);
    }

    [Fact]
    public async Task Deep_nesting_is_rejected_before_schema_validation()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 40)) + "1" + new string('}', 40);

        var (evt, issues) = await Parse(deep);

        Assert.Null(evt);
        Assert.Equal("$", Assert.Single(issues).Path);
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private static IngestEvent Event(string kind = "runtime", DateTimeOffset? observed = null, DateTimeOffset? started = null, string? method = "application-runtime-manifest-v1") =>
        new("e-1", kind, "inst", "node", observed ?? Now.AddMinutes(-1), started ?? (kind == "runtime" ? Now.AddMinutes(-5) : null), method, null, null, [], "{}", new string('0', 64));

    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void The_future_tolerance_of_the_policy_is_inclusive(int secondsAhead, bool accepted)
    {
        var reasons = EventIngest.Judge(Event(observed: Now.AddSeconds(secondsAhead), started: Now), NodeResolutionStatus.Resolved, false,
            EvidencePolicies.Default(Guid.NewGuid()), Now);

        Assert.Equal(accepted, reasons.Count == 0);
    }

    [Fact]
    public void Reasons_accumulate_and_a_change_may_still_speak_about_a_decommissioned_node()
    {
        var policy = EvidencePolicies.Default(Guid.NewGuid());

        var many = EventIngest.Judge(Event(observed: Now.AddHours(1), started: Now.AddHours(2), method: "guess"), NodeResolutionStatus.Unmapped, false, policy, Now);
        var change = EventIngest.Judge(Event("change", method: null), NodeResolutionStatus.Resolved, true, policy, Now);
        var runtime = EventIngest.Judge(Event(), NodeResolutionStatus.Resolved, true, policy, Now);

        Assert.Equal([QuarantineReasons.NodeUnknown, QuarantineReasons.ObservedInFuture, QuarantineReasons.ProcessStartAfterObservation,
            QuarantineReasons.MethodNotInPolicy], many);
        Assert.Empty(change);
        Assert.Equal([QuarantineReasons.NodeDecommissioned], runtime);
    }
}
