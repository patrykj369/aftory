// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Aftory.Api.Endpoints;
using Aftory.Api.Http;

namespace Aftory.UnitTests;

/// <summary>PSCP-194: a null in a list stops at the door, unless the endpoint declares that it names such an entry itself.</summary>
public class NoEmptyEntriesTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(NoEmptyEntries.Apply),
    };

    [Theory]
    [InlineData(typeof(FlowEndpoints.FlowBody), """{"triggers":[null]}""")]
    [InlineData(typeof(FlowEndpoints.FlowBody), """{"actions":[null]}""")]
    [InlineData(typeof(AlertEndpoints.RuleBody), """{"channels":["in_app",null]}""")]
    [InlineData(typeof(AlertEndpoints.RuleBody), """{"escalation":[{"roles":[null]}]}""")]
    [InlineData(typeof(AlertEndpoints.ResponseTargetsBody), """{"items":[null]}""")]
    [InlineData(typeof(AssessmentEndpoints.AssessmentBody), """{"evidenceRefs":[null]}""")]
    [InlineData(typeof(SourceEndpoints.PolicyBody), """{"runtimeMethods":[null]}""")]
    public void Empty_entries_are_refused(Type body, string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, body, Options));

    [Fact]
    public void A_list_declared_with_empty_entries_arrives_as_sent()
    {
        var facts = JsonSerializer.Deserialize<EnvironmentEndpoints.FactsBody>("""{"items":[null]}""", Options)!;

        Assert.Null(Assert.Single(facts.Items!));
    }
}
