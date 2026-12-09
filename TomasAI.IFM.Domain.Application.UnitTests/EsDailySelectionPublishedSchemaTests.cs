using System.Text.Json;
using MessagePack;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Configuration;
using TomasAI.IFM.Domain.Strategy.Contracts.Shared.Canonical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailySelectionPublishedSchemaTests
{
    static readonly DateTime At = new(2026, 11, 4, 14, 33, 0, DateTimeKind.Utc);
    static readonly EsDailyStopRiskPolicy StopPolicy = new(1, .02m, 2, 2); // explicit technical parameters

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public async Task Actual_resolver_and_wire_preserve_declared_workflow2_and_stop_risk2_without_relaxing_publication(EsDailyStrategyKind kind)
    {
        var binding = await ResolveAsync(kind);
        var read = MessagePackSerializer.Deserialize<TradeSelectionBinding>(MessagePackSerializer.Serialize(binding));
        TradeSelectionContracts.ValidateBinding(read);
        var riskRow = Assert.Single(read.PipelinePolicies, value => value.Kind == CatalogPipelineParameterKind.RiskManagement);
        var risk = RiskParameterSet.Read(riskRow.PayloadJson);
        Assert.Equal(2, riskRow.SchemaVersion); Assert.Equal(2, risk.Version);
        Assert.Equal(EsDailyStopRiskPolicy.Basis, risk.FuturesLossBasis);
        Assert.Equal(.02m, risk.PerTradeRiskFraction); Assert.Equal(1, risk.MaximumUnits);
        Assert.Equal(25000m, risk.MarginPerGrossContract); Assert.Equal(2m, risk.FuturesRoundTripCommissionUsd);
        Assert.Equal(2, risk.FuturesExecutionAllowanceTicks); Assert.Equal(1m, risk.FeePerGrossContract);
        Assert.Equal(riskRow.PayloadSha256, risk.Hash());
        var activation = Assert.Single(read.PipelinePolicies, value => value.Kind == CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow);
        Assert.Equal(2, activation.SchemaVersion);
        Assert.Equal(activation.PayloadSha256, TradeSelectionActivation.Read(activation.PayloadJson).Hash());
    }

    [Theory]
    [InlineData("unknown-schema")]
    [InlineData("wrong-kind")]
    [InlineData("draft")]
    [InlineData("future-effective")]
    [InlineData("retired")]
    [InlineData("changed-risk-basis")]
    [InlineData("changed-payload-hash")]
    [InlineData("activation-schema-mismatch")]
    public async Task Unsupported_or_changed_published_policy_evidence_still_fails_closed(string failure)
    {
        var binding = await ResolveAsync(EsDailyStrategyKind.MorningBull);
        var kind = failure == "activation-schema-mismatch" ? CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow : CatalogPipelineParameterKind.RiskManagement;
        var original = binding.PipelinePolicies.Single(value => value.Kind == kind);
        var changed = failure switch
        {
            "unknown-schema" => original with { SchemaVersion = 3 },
            "wrong-kind" => original with { Kind = CatalogPipelineParameterKind.RegimeDiscovery },
            "draft" => original with { Status = CatalogLifecycleStatus.Draft },
            "future-effective" => original with { EffectiveFromUtc = At.AddTicks(1) },
            "retired" => original with { RetiredAtUtc = At },
            "changed-risk-basis" => original with { PayloadJson = original.PayloadJson.Replace(EsDailyStopRiskPolicy.Basis, "unsupported-risk-basis", StringComparison.Ordinal) },
            "changed-payload-hash" => original with { PayloadSha256 = new string('0', 64) },
            "activation-schema-mismatch" => original with { SchemaVersion = 1 },
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        var altered = TradeSelectionContracts.Seal(binding with
        { PipelinePolicies = binding.PipelinePolicies.Select(value => value.Kind == kind ? changed : value).ToArray() });
        Assert.ThrowsAny<ArgumentException>(() => TradeSelectionContracts.ValidateBinding(altered));
    }

    sealed class PublishedEvidenceFactAttribute : FactAttribute
    {
        public PublishedEvidenceFactAttribute()
        { if (Environment.GetEnvironmentVariable("IFM_ES_DAILY_PIPELINE_POLICY_EVIDENCE") is not { Length: > 0 }) Skip = "Requires retained original public-run published policy rows."; }
    }

    [PublishedEvidenceFact]
    public async Task All_twelve_original_public_run_policy_rows_qualify_all_three_unchanged_catalogs_after_wire_transport()
    {
        using var file = JsonDocument.Parse(await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable("IFM_ES_DAILY_PIPELINE_POLICY_EVIDENCE")!));
        Assert.Equal("ActualOwnedPublishedPipelinePolicyReadOnly", file.RootElement.GetProperty("Kind").GetString());
        var rows = file.RootElement.GetProperty("Rows").EnumerateArray().Select(row => new SelectionPipelinePolicySnapshot
        {
            Kind = row.GetProperty("table_name").GetString() switch
            {
                "intrinsic_time_strategy_workflow_parameter_set" => CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow,
                "risk_management_parameter_set" => CatalogPipelineParameterKind.RiskManagement,
                "order_composition_parameter_set" => CatalogPipelineParameterKind.OrderComposition,
                "trade_selection_parameter_set" => CatalogPipelineParameterKind.TradeSelection,
                _ => throw new InvalidDataException("Unexpected original policy table")
            },
            Id = row.GetProperty("parameter_set_id").GetGuid(), Version = row.GetProperty("version").GetInt32(),
            SchemaVersion = row.GetProperty("schema_version").GetInt16(), Status = (CatalogLifecycleStatus)row.GetProperty("status").GetInt16(),
            EffectiveFromUtc = row.GetProperty("effective_from_utc").GetDateTimeOffset().UtcDateTime,
            RetiredAtUtc = row.GetProperty("retired_at_utc").ValueKind == JsonValueKind.Null ? null : row.GetProperty("retired_at_utc").GetDateTimeOffset().UtcDateTime,
            PayloadJson = row.GetProperty("payload_json").GetString()!, PayloadSha256 = row.GetProperty("payload_sha256").GetString()!
        }).ToArray();
        Assert.Equal(12, rows.Length);
        foreach (var row in rows) TradeSelectionContracts.ValidatePipelinePolicy(row);
        foreach (var kind in Enum.GetValues<EsDailyStrategyKind>())
        {
            var binding = await ResolveAsync(kind, rows);
            TradeSelectionContracts.ValidateBinding(MessagePackSerializer.Deserialize<TradeSelectionBinding>(MessagePackSerializer.Serialize(binding)));
        }
    }

    internal static async Task<TradeSelectionBinding> ResolveAsync(EsDailyStrategyKind kind, SelectionPipelinePolicySnapshot[]? original = null)
    {
        var draft = EsDailyExecutionCatalog.Create(kind, 17, stopRiskPolicy: StopPolicy);
        SelectionPipelinePolicySnapshot Row(CatalogPipelineParameterKind type, Guid id, int version, short schema, string json, string hash)
            => original?.Single(value => value.Kind == type && value.Id == id && value.Version == version)
                ?? new() { Kind = type, Id = id, Version = version, SchemaVersion = schema, PayloadJson = json, PayloadSha256 = hash,
                    Status = CatalogLifecycleStatus.Published, EffectiveFromUtc = At.AddDays(-2) };
        var policies = new[]
        {
            Row(CatalogPipelineParameterKind.TradeSelection, draft.Selection.ParameterSetId, draft.Selection.Version, draft.Selection.SchemaVersion, TradeSelectionPolicy.Serialize(draft.Selection), TradeSelectionPolicy.Hash(draft.Selection)),
            Row(CatalogPipelineParameterKind.OrderComposition, draft.Construction.ParameterSetId, draft.Construction.Version, draft.Construction.SchemaVersion, draft.Construction.Serialize(), draft.Construction.Hash()),
            Row(CatalogPipelineParameterKind.RiskManagement, draft.Risk.ParameterSetId, draft.Risk.Version, draft.Risk.SchemaVersion, draft.Risk.Serialize(), draft.Risk.Hash()),
            Row(CatalogPipelineParameterKind.IntrinsicTimeStrategyWorkflow, draft.Activation.ParameterSetId, draft.Activation.Version, draft.Activation.SchemaVersion, draft.Activation.Serialize(), draft.Activation.Hash())
        };
        var database = Substitute.For<IConfigurationDbContext>();
        database.GetEffectiveTradeSelectionVersionAsync(draft.Selection.ParameterSetId, draft.Selection.Version, TradeSelectionPolicy.Hash(draft.Selection), At, default)
            .Returns(new ResolvedTradeSelectionParameterSet(draft.Selection, TradeSelectionPolicy.Hash(draft.Selection), ConfigurationParameterSetStatus.Published, At.AddDays(-2), null));
        database.GetSelectionPipelinePolicyAsync(Arg.Any<CatalogPipelineParameterKind>(), Arg.Any<Guid>(), Arg.Any<int>(), default)
            .Returns(call => policies.Single(value => value.Kind == call.Arg<CatalogPipelineParameterKind>() && value.Id == call.Arg<Guid>() && value.Version == call.Arg<int>()));
        var nodes = draft.Definitions.Select(definition => new StoredStrategyCatalogDefinition(definition,
            StrategyCatalogValidation.ContentHash(definition), CatalogLifecycleStatus.Published, At.AddDays(-2), "controlled-test", At.AddDays(-2), "controlled-test", null, null)).ToArray();
        var deployment = draft.Activation.DeploymentKeys.Single();
        var reader = Substitute.For<IStrategyDeploymentReader>();
        reader.ReadPublishedAsync(database, deployment, At, default).Returns(new StrategyCatalogSnapshot(deployment, At, nodes,
            SelectionCatalogTransport.GraphHash(deployment, nodes)));
        var binding = await new StrategySelectionUniverseResolver(database, reader).ResolveAsync(draft.Activation, Guid.NewGuid(), 1,
            Guid.NewGuid(), At, At.AddSeconds(10), DateOnly.FromDateTime(At));
        // The normal resolver binds the 3 deployed downstream policies. Include
        // its separately published activation as well to qualify that declared
        // owner schema under the same exact evidence/wire boundary.
        return TradeSelectionContracts.Seal(binding with { PipelinePolicies = [.. binding.PipelinePolicies, policies[3]] });
    }
}
