// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Ai;
using Aftory.Infrastructure.Questions;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-097 (docs/75), T-AI-01/07: a question takes only its own fields; rows are picked by plain word matching; nothing
/// of the data may leave the installation; an answer cannot declare everything in order while units are open.
/// </summary>
public class DataAssistantTests
{
    private static readonly DataAnswerFeature Feature = new(null!);

    private static DataRow Row(string name, string standing = DataStandings.Found, string state = "affected") =>
        new(DataRefs.For("t", name), standing, [new("installation", name, name)], new Dictionary<string, string?> { ["installation"] = name, ["customer"] = $"Klient {name}", ["state"] = state });

    private static DataAnswer Answer(int found, int undecided, int clear, params DataRow[] rows) =>
        new(DataQuestionKeys.AffectedCustomers, found > 0 ? DataOutcomes.Found : undecided > 0 ? DataOutcomes.Undecided : found + undecided + clear == 0 ? DataOutcomes.NoData : DataOutcomes.None,
            "installations", found + undecided + clear, found, undecided, clear, new Dictionary<string, int> { ["affected"] = found },
            [new("product", "p", "Ledger")], new Dictionary<string, string?> { ["sha256"] = "9999", ["closure"] = "blocked" }, rows.Length, rows,
            [new(DataLimits.ScopeTruncated, 2000)], "test-v1", 1, DateTimeOffset.UnixEpoch);

    private static string? Refs(string json, out string? problem) => Feature.NormaliseRefs(JsonDocument.Parse(json).RootElement, out problem);

    [Theory]
    [InlineData("""{"question":"affected_customers"}""", null)]
    [InlineData("""{"question":"stale_evidence","text":"  Which host\nis old? "}""", null)]
    [InlineData("""{"question":"affected_customers","sql":"select 1"}""", "sql")]
    [InlineData("""{"question":"affected_customers","customerId":"' or 1=1"}""", "customerId")]
    [InlineData("""{"question":"campaign_blockers"}""", "campaignId")]
    [InlineData("""{"question":"fleet_backlog","vulnerabilityId":"CVE-2026-1"}""", "vulnerabilityId")]
    [InlineData("""{"question":"report_review","reportKind":"passwords","reportId":"5b2f2a3c-6a43-4a8e-9b0a-0f6d2f1c0001"}""", "reportKind")]
    [InlineData("""{"question":"everything"}""", "question")]
    [InlineData("""{"question":["affected_customers"]}""", "question")]
    [InlineData("[]", "question")]
    public void A_question_takes_its_own_scope_and_nothing_else(string json, string? wrong)
    {
        var refs = Refs(json, out var problem);
        if (wrong is null)
        {
            Assert.Null(problem);
            Assert.DoesNotContain("\\n", refs, StringComparison.Ordinal);
        }
        else
        {
            Assert.Null(refs);
            Assert.Contains(wrong, problem, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Rows_with_the_words_of_the_question_come_first_and_the_order_is_repeatable()
    {
        var rows = Enumerable.Range(1, 30).Select(i => Row($"host-{i:000}")).Append(Row("łódź-prod")).ToList();
        Assert.Equal(rows.Take(5), DataRetrieval.Pick(rows, null, 5));
        Assert.Equal("łódź-prod", DataRetrieval.Pick(rows, "Co z LODZ-PROD?", 5)[0].Cells["installation"]);
        Assert.Equal("host-027", DataRetrieval.Pick(rows, "What about host-027, please?", 5)[0].Cells["installation"]);
        Assert.Equal(DataRetrieval.Pick(rows, "host-027 host-003", 5), DataRetrieval.Pick(rows, "host-027 host-003", 5));
        Assert.Equal(rows.Take(5), DataRetrieval.Pick(rows, "nothing like it", 5));
    }

    [Fact]
    public void A_row_id_comes_from_its_record_and_holds_no_digit()
    {
        var ids = Enumerable.Range(0, 2000).Select(i => DataRefs.For("x", $"{i}")).ToList();
        Assert.Equal(2000, ids.Distinct().Count());
        Assert.All(ids, id => Assert.DoesNotContain(id, char.IsDigit));
        Assert.Equal(DataRefs.For("x", "7"), DataRefs.For("x", "7"));
    }

    [Fact]
    public void Nothing_of_the_data_or_the_question_may_go_to_an_outside_service_and_all_of_it_is_declared()
    {
        Assert.True(AiGatewayService.LocalOnly(Feature));
        Assert.Empty(AiContextPolicy.ExternalCategories(Feature));
        var context = DataAnswerFeature.Context(Answer(1, 1, 1, Row("a"), Row("b", DataStandings.Undecided, "unknown")), "What of b?");
        Assert.Empty(AiContextPolicy.Apply(Feature, context, AiProviderLocation.Local).Omitted);
        Assert.All(AiContextPolicy.Apply(Feature, context, AiProviderLocation.External).Context.Items, i => Assert.Empty(i.Content));
        // A hash would let any made-up number pass as given.
        Assert.DoesNotContain("9999", JsonSerializer.Serialize(context.Items), StringComparison.Ordinal);
        Assert.False(DataAnswerFeature.Context(Answer(0, 0, 1), null).NoData);
        Assert.True(DataAnswerFeature.Context(Answer(0, 0, 0), null).NoData);
    }

    [Theory]
    [InlineData("All customers are safe.", true)]
    [InlineData("Every installation in scope is up to date.", true)]
    [InlineData("No installations are affected.", true)]
    [InlineData("None of the customers is vulnerable.", true)]
    [InlineData("Wszystkie instalacje są naprawione.", true)]
    [InlineData("Żaden klient nie jest podatny.", true)]
    [InlineData("Każdy węzeł ma aktualne dowody.", true)]
    [InlineData("Każdy serwer ma aktualne dowody.", true)]
    [InlineData("All servers are up to date.", true)]
    [InlineData("No servers are outdated.", true)]
    [InlineData("Żaden serwer nie jest podatny.", true)]
    [InlineData("Not all installations are fixed.", false)]
    [InlineData("Nie wszystkie instalacje są naprawione.", false)]
    [InlineData("One installation is affected and one is undecided.", false)]
    [InlineData("Jedna instalacja jest podatna, jedna bez rozstrzygnięcia.", false)]
    public void An_answer_cannot_declare_everything_in_order_while_units_are_open(string text, bool claims)
    {
        Assert.Equal(claims, DataClaims.CoversEverything(text));
        var answer = new JsonObject { ["answered"] = true, ["summary"] = text, ["points"] = new JsonArray(new JsonObject { ["text"] = "See the counts.", ["sources"] = new JsonArray("result") }) };
        var open = Feature.Validate(answer.DeepClone().AsObject(), DataAnswerFeature.Context(Answer(0, 1, 1, Row("b", DataStandings.Undecided)), null), out var problem);
        Assert.Equal(claims ? "coverage_claim" : null, problem);
        Assert.Equal(claims, open is null);
        // With everything settled the same sentence is what the data says.
        Assert.NotNull(Feature.Validate(answer.DeepClone().AsObject(), DataAnswerFeature.Context(Answer(0, 0, 2), null), out _));
    }

    [Theory]
    [InlineData("Nordwind runs a release assessed as affected, without a confirmed fix.", "b", "undecided_claim")]
    [InlineData("Nordwind ma podatne wydanie bez potwierdzonej poprawki.", "b", "undecided_claim")]
    [InlineData("Nobody knows whether Nordwind is affected.", "b", null)]
    [InlineData("Nie wiadomo, czy Nordwind jest podatny.", "b", null)]
    [InlineData("Nordwind is undecided.", "b", null)]
    [InlineData("Nordwind is affected.", "a", null)]
    public void What_is_undecided_cannot_be_told_as_affected(string text, string row, string? refusal)
    {
        var context = DataAnswerFeature.Context(Answer(1, 1, 0, Row("a"), Row("b", DataStandings.Undecided)), null);
        var source = context.Items.Where(i => i.Kind == DataAnswerFeature.RowKind).ElementAt(row == "a" ? 0 : 1).Id;
        var valid = Feature.Validate(Worded("One matches and one is undecided.", text, source), context, out var problem);
        Assert.Equal(refusal, problem);
        Assert.Equal(refusal is null, valid is not null);

        // With nothing found, the claim is refused whatever it cites, also in the summary.
        var none = DataAnswerFeature.Context(Answer(0, 1, 1, Row("b", DataStandings.Undecided)), null);
        Assert.Null(Feature.Validate(Worded("Nordwind is affected.", "See the counts."), none, out problem));
        Assert.Equal("undecided_claim", problem);
    }

    [Fact]
    public void A_repeated_question_is_no_answer_and_a_repeated_point_is_shown_once()
    {
        var context = DataAnswerFeature.Context(Answer(1, 0, 0, Row("a")), "Which node is it?");
        Assert.Null(Feature.Validate(Worded("Which node is it", "One matches."), context, out var problem));
        Assert.Equal("no_content", problem);
        Assert.Null(Feature.Validate(Worded("One matches.", "Which node is it?"), context, out problem));
        Assert.Equal("no_content", problem);

        var twice = Worded("One matches.", "See the counts.");
        twice["points"]!.AsArray().Add(twice["points"]![0]!.DeepClone());
        Assert.Single(Feature.Validate(twice, context, out _)!["points"]!.AsArray());
    }

    [Theory]
    [InlineData("Nikt nie jest zaznaczony jako zaznaczony jako zaznaczony jako zaznaczony jako zaznaczony.", "no_content")]
    [InlineData("The remaining 3 units are undecided.", "wrong_count")]
    [InlineData("Undecided: 2; nobody knows yet.", "wrong_count")]
    [InlineData("Nierozstrzygnięte: 2 z 3 instalacji.", "wrong_count")]
    [InlineData("1 of 3 matches and 1 is undecided.", null)]
    [InlineData("1 z 3 instalacji pasuje, 1 pozostaje bez rozstrzygnięcia.", null)]
    public void A_loop_or_more_undecided_units_than_there_are_is_refused(string text, string? refusal)
    {
        var context = DataAnswerFeature.Context(Answer(1, 1, 1, Row("a-2"), Row("b", DataStandings.Undecided)), null);
        Feature.Validate(Worded("One of the units matches.", text), context, out var problem);
        Assert.Equal(refusal, problem);
    }

    [Fact]
    public void Names_and_codes_on_their_own_are_left_out()
    {
        var answer = Worded("One of the units matches.", "See the counts.");
        answer["points"]!.AsArray().Add(new JsonObject { ["text"] = "affected", ["sources"] = new JsonArray("result") });
        answer["unknowns"] = new JsonArray("Nordwind", "Nobody measured it yet.", "Nobody measured it yet.");
        var valid = Feature.Validate(answer, DataAnswerFeature.Context(Answer(1, 1, 1, Row("a")), null), out _)!;
        Assert.Single(valid["points"]!.AsArray());
        Assert.Equal("Nobody measured it yet.", Assert.Single(valid["unknowns"]!.AsArray())!.GetValue<string>());
    }

    private static JsonObject Worded(string summary, string point, string source = "result") => new()
    {
        ["summary"] = summary,
        ["points"] = new JsonArray(new JsonObject { ["text"] = point, ["sources"] = new JsonArray(source) }),
        ["answered"] = true,
    };

    [Fact]
    public void The_data_can_only_fail_to_answer_a_question_somebody_asked()
    {
        static JsonObject NotAnswered() => new()
        {
            ["summary"] = "One matches.",
            ["points"] = new JsonArray(new JsonObject { ["text"] = "See the counts.", ["sources"] = new JsonArray("result") }),
            ["answered"] = false,
        };
        var asked = Feature.Validate(NotAnswered(), DataAnswerFeature.Context(Answer(1, 0, 1, Row("a")), "What does it cost?"), out _);
        Assert.Equal("""{"answered":false}""", asked!.ToJsonString());
        // Without one the rules have the answer; a small model's flag must not throw its wording away.
        var plain = Feature.Validate(NotAnswered(), DataAnswerFeature.Context(Answer(1, 0, 1, Row("a")), null), out _);
        Assert.Equal((true, "One matches."), (plain!["answered"]!.GetValue<bool>(), plain["summary"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public async Task The_synthetic_adapter_answers_in_the_required_shape(string language)
    {
        var context = DataAnswerFeature.Context(Answer(1, 1, 1, Row("a"), Row("b", DataStandings.Undecided, "unknown")), "What of b?");
        var response = await new FakeAiProvider().CompleteAsync(new AiRequest(Feature.Key, Feature.Version, Feature.Instructions, context, Feature.OutputSchema, 8000, language), CancellationToken.None);
        var valid = Feature.Validate(AiOutput.Parse(response.Text, 8000, out _)!, context, out var problem);
        Assert.Null(problem);
        Assert.True(valid!["answered"]!.GetValue<bool>());
        Assert.Single(valid["unknowns"]!.AsArray());
    }
}
