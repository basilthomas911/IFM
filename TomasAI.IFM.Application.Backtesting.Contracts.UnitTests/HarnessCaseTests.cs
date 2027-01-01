using System.Text;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseData;

namespace TomasAI.IFM.Application.Backtesting.Contracts.UnitTests;

public sealed class HarnessCaseTests
{
    [Fact]
    public void Schema_exposes_required_inputs_and_strict_nested_contracts()
    {
        var schema = HarnessCaseSchema.Create();
        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.Contains("Funding", schema["required"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(1, schema["properties"]!["Version"]!["const"]!.GetValue<int>());
        Assert.Contains("BackingPerContractUsd", schema.ToJsonString());
    }

    [Fact]
    public void Embedding_a_case_in_an_envelope_preserves_strict_enum_and_duplicate_validation()
    {
        var options = new JsonSerializerOptions { Converters = { new HarnessCaseConverter() } };
        var json = JsonSerializer.Serialize(new Envelope(Case()), options);
        var copy = JsonSerializer.Deserialize<Envelope>(json, options)!;
        Assert.Equal(HarnessCaseReader.Fingerprint(Case()), HarnessCaseReader.Fingerprint(copy.CaseData));
        Assert.ThrowsAny<Exception>(() => JsonSerializer.Deserialize<Envelope>(json.Replace("\"Profit\"", "0"), options));
    }

    sealed record Envelope(HarnessCase CaseData);

    [Fact]
    public void Admitted_case_identity_survives_mutation_of_input_and_returned_arrays()
    {
        var input = Case(); var admitted = new HarnessCaseSnapshot(input); var original = admitted.Sha256;
        input.Roots[0] = "missing"; input.Sources[0].Contracts[0] = "VX20261216";
        var copy = admitted.Read(); copy.Components[0].RequiredApiSignatures[0] = "forged";
        copy.Sources[0].Contracts[0] = "VX20261216";
        Assert.Equal(original, HarnessCaseReader.Fingerprint(admitted.Read()));
        Assert.Equal("ES20261218", admitted.Read().Sources[0].Contracts[0]);
        Assert.Equal("workflow", Assert.Single(admitted.Read().Roots));
    }

    public static HarnessCase Case() => new(1, "descriptive-only", new string('a', 64),
        DateTimeOffset.Parse("2026-11-04T14:30:00Z"), DateTimeOffset.Parse("2026-11-04T22:00:00Z"),
        new(50000, 25000, 50000, 1, .02m, 1000),
        new("ES.Daily.MorningBull.GuardedEntry.v1", HarnessEntryEvidence.MorningBull, HarnessPnlSign.Profit,
            "PLAN.ES_DAILY.NATIVE_EXTENSION", 1, false), [],
        [new("history", HarnessSourceKind.SeedBars, "sources/history.json", 1, new string('b', 64),
            "bars.v1", "normal.v1", ["ES20261218"], DateTimeOffset.Parse("2025-11-04T00:00:00Z"),
            DateTimeOffset.Parse("2026-11-04T14:30:00Z"), DateTimeOffset.Parse("2026-11-04T00:00:00Z"))],
        [new("producer", [], ["history"], ["ReadEmaSeedBarsAsync(contract,frame,count,token)"], ["IndicatorProducer"], []),
            new("workflow", ["producer"], [], [], ["WorkflowInputPreparationService"], [])], ["workflow"]);

    [Fact]
    public void Roundtrip_retains_explicit_data_and_dependency_first_closure()
    {
        var original = Case(); var copy = HarnessCaseReader.Read(HarnessCaseReader.Write(original));
        Assert.Equal(HarnessCaseReader.Fingerprint(original), HarnessCaseReader.Fingerprint(copy));
        Assert.Equal(["producer", "workflow"], HarnessCaseReader.Closure(copy));
        Assert.Equal(50000m, copy.Funding.BackingPerContractUsd);
        Assert.Equal(.02m, copy.Funding.PerTradeRiskFraction);
    }

    [Theory]
    [InlineData("unknown")][InlineData("duplicate")][InlineData("nested-duplicate")][InlineData("missing")][InlineData("numeric-enum")]
    public void Json_boundaries_reject_ambiguous_or_incomplete_inputs(string fault)
    {
        var json = Encoding.UTF8.GetString(HarnessCaseReader.Write(Case()));
        json = fault switch
        {
            "unknown" => json.Replace("\"Version\":1", "\"Unknown\":true,\"Version\":1"),
            "duplicate" => json.Replace("\"Version\":1", "\"Version\":1,\"Version\":1"),
            "nested-duplicate" => json.Replace("\"InitialCapitalUsd\":50000", "\"InitialCapitalUsd\":50000,\"InitialCapitalUsd\":1"),
            "missing" => json.Replace("\"MaximumContracts\":1,", ""),
            "numeric-enum" => json.Replace("\"Profit\"", "0"),
            _ => throw new InvalidOperationException()
        };
        Assert.ThrowsAny<Exception>(() => HarnessCaseReader.Read(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Unknown_dependencies_and_cycles_are_rejected_even_outside_selected_root()
    {
        var c = Case();
        Assert.Throws<InvalidDataException>(() => HarnessCaseReader.Validate(c with {
            Components = [.. c.Components, new("unused", ["missing"], [], [], [], [])] }));
        Assert.Throws<InvalidDataException>(() => HarnessCaseReader.Validate(c with {
            Components = [.. c.Components, new("unused", ["unused"], [], [], [], [])] }));
    }

    [Theory]
    [InlineData("../history.json")][InlineData("C:/history.json")][InlineData("https://example/history")][InlineData("sources\\history.json")]
    [InlineData("sources/NUL.json")][InlineData("sources/COM1")][InlineData("sources/alias.")][InlineData("sources/alias ")]
    public void Sources_cannot_escape_the_package_or_select_a_live_provider(string path)
    {
        var c = Case();
        Assert.Throws<InvalidDataException>(() => HarnessCaseReader.Validate(c with { Sources = [c.Sources[0] with { RelativePath = path }] }));
    }

    [Fact]
    public void A_future_publication_cannot_prepare_an_earlier_case()
    {
        var c = Case(); var publication = new HarnessPublication("regime", Guid.NewGuid(), 2, new string('c', 64),
            c.StartUtc.AddSeconds(1), c.StartUtc, "ES/Daily", 1);
        Assert.Throws<InvalidDataException>(() => HarnessCaseReader.Validate(c with { Publications = [publication] }));
    }

    [Fact]
    public void Renaming_a_case_never_selects_funding_or_expected_outcomes()
    {
        var a = Case(); var b = a with { Id = "MorningBearLoss.SingleActor.v1" };
        HarnessCaseReader.Validate(b);
        Assert.Equal(a.Funding, b.Funding); Assert.Equal(a.Lifecycle, b.Lifecycle);
        Assert.True(b.Lifecycle.Matches(398, "PLAN.ES_DAILY.NATIVE_EXTENSION"));
        Assert.False(b.Lifecycle.Matches(-502, "PLAN.ES_DAILY.TRAILING_STOP"));
    }

    [Theory]
    [InlineData(49999, 50000, .02, 1000)]
    [InlineData(50000, 50000, .02, 2500)]
    public void Insufficient_backing_or_inconsistent_risk_budget_is_rejected(decimal capital, decimal backing, double risk, decimal budget)
    {
        var c = Case();
        Assert.Throws<InvalidDataException>(() => HarnessCaseReader.Validate(c with { Funding = c.Funding with {
            InitialCapitalUsd = capital, BackingPerContractUsd = backing, PerTradeRiskFraction = (decimal)risk, MaximumRiskPerTradeUsd = budget } }));
    }
}
