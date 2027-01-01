using System.Text.Json;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;

namespace TomasAI.IFM.Domain.Reference.UnitTests.ParameterSets;

public sealed class EsDailyParameterSetTests
{
    [Fact]
    public void Absent_single_actor_profile_preserves_the_legacy_fourteen_key_wire_shape()
    {
        var root = Portfolio();
        var bytes = MessagePack.MessagePackSerializer.Serialize(root);
        var reader = new MessagePack.MessagePackReader(bytes);
        Assert.Equal(14, reader.ReadArrayHeader());
        Assert.DoesNotContain("SingleActorExecution", JsonSerializer.Serialize(root));
        Assert.Null(MessagePack.MessagePackSerializer.Deserialize<EsDailyPortfolioParameterSet>(bytes).SingleActorExecution);
    }

    [Fact]
    public void Single_actor_profile_binds_four_policies_and_never_changes_existing_assignments_implicitly()
    {
        var root = Portfolio() with { Enabled = true, Strategies = Enumerable.Range(0, 4)
            .Select(_ => Ref(ParameterSchemaRegistry.EsDailyStrategyComponent)).ToArray() };
        var profile = new EsDailySingleActorExecutionProfile { Enabled = true, GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid(),
            MinimumGrantRevision = 1, PublishedPolicySourceEventId = 10, ExactContract = "ES20261218",
            PolicyManifestHash = EsDailyExecutionProfileModel.ManifestHash(root) };
        root = root with { SingleActorExecution = profile };
        Assert.Empty(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(root), 1));
        var decoded = ParameterValueCodec.Decode(ParameterValueCodec.Encode(ParameterSetValue.From(root)));
        Assert.Equal(profile, Assert.IsType<EsDailyPortfolioParameterValue>(decoded).Value.SingleActorExecution);
        Assert.NotEmpty(EsDailyExecutionProfileModel.Validate(root with { FundId = root.FundId + 1 }));
        Assert.NotEmpty(EsDailyExecutionProfileModel.Validate(root with { SingleActorExecution = profile with { IdentifierBlocksPerPool = 2, IdentifierLowWatermark = 101 } }));
        Assert.NotEmpty(EsDailyExecutionProfileModel.Validate(root with { SingleActorExecution = profile with { GateToBrokerOptimizationTargetMicroseconds = 250_000 } }));
        Assert.False(new EsDailySingleActorExecutionProfile().Enabled);
    }

    [Theory][InlineData(1,true)][InlineData(15,true)][InlineData(16,false)]
    public void StoneXRequiresExplicitPublishedCapitalPolicyAndBoundedCap(int contracts,bool valid)
    {
        var p=Portfolio() with{MaximumContracts=contracts,ContractCapitalPolicyVersion=EsDailyExecutionProfileModel.StoneXCapitalPolicyVersion};
        Assert.Equal(valid,Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p),1).Length==0);
        var copy=MessagePack.MessagePackSerializer.Deserialize<EsDailyPortfolioParameterSet>(MessagePack.MessagePackSerializer.Serialize(p));
        Assert.Equal(contracts,copy.MaximumContracts);Assert.Equal(p.ContractCapitalPolicyVersion,copy.ContractCapitalPolicyVersion);Assert.Equal(EsDailyExecutionProfileModel.ManifestHash(p),EsDailyExecutionProfileModel.ManifestHash(copy));
    }
    [Fact] public void UnknownCapitalPolicyAndUnpinnedQuantityAreRejected()
    {
        var p=Portfolio();Assert.False(EsDailyExecutionProfileModel.SupportedContractCap(p with{MaximumContracts=15}));
        Assert.False(EsDailyExecutionProfileModel.SupportedContractCap(p with{MaximumContracts=15,ContractCapitalPolicyVersion="unknown"}));
        var oldHash=EsDailyExecutionProfileModel.ManifestHash(p);
        Assert.NotEqual(oldHash,EsDailyExecutionProfileModel.ManifestHash(p with{ContractCapitalPolicyVersion=EsDailyExecutionProfileModel.StoneXCapitalPolicyVersion}));
    }
    static ParameterVersionRef Ref(string component) => new(Guid.NewGuid(), 1, component, new('a', 64));
    static EsDailyPortfolioParameterSet Portfolio() => new()
    {
        ParameterSetId = Guid.NewGuid(), Version = 1, AccountAlias = "IsolatedEs", FundId = 101, PortfolioId = 7,
        Strategies = Enumerable.Range(0, 3).Select(_ => Ref(ParameterSchemaRegistry.EsDailyStrategyComponent)).ToArray(),
        Filter = Ref(ParameterSchemaRegistry.EsDailyFailureFilterComponent), Guard = Ref(ParameterSchemaRegistry.EsDailyMorningGuardComponent)
    };
    static EsDailyParameterModel Model(string code) => new(code);

    [Theory]
    [InlineData(ParameterSchemaRegistry.EsDailyPortfolioComponent)]
    [InlineData(ParameterSchemaRegistry.EsDailyStrategyComponent)]
    [InlineData(ParameterSchemaRegistry.EsDailyFailureFilterComponent)]
    [InlineData(ParameterSchemaRegistry.EsDailyMorningGuardComponent)]
    public void New_typed_variants_preserve_identity_schema_and_binary_round_trip(string code)
    {
        var descriptor = ParameterComponentModelRegistry.Get(code);
        var value = descriptor.CreateTypedDraft(Guid.NewGuid()).WithIdentity(Guid.NewGuid(), 3);
        var decoded = ParameterValueCodec.Decode(ParameterValueCodec.Encode(value));
        Assert.Equal(value.SetId, decoded.SetId); Assert.Equal(3, decoded.Version); Assert.Equal(code, decoded.ComponentCode);
        Assert.Equal(ParameterValueCodec.Hash(value), ParameterValueCodec.Hash(decoded));
        Assert.Empty(ParameterSchemaRegistry.Default.ValidateStructure(code, 1, descriptor.CreateDraftPayload(Guid.NewGuid())));
    }

    [Theory]
    [InlineData("MES", TimeFrameType.Daily)]
    [InlineData("NQ", TimeFrameType.Daily)]
    [InlineData("GC", TimeFrameType.Daily)]
    [InlineData("CL", TimeFrameType.Daily)]
    [InlineData("ES", TimeFrameType.Weekly)]
    [InlineData("ES", TimeFrameType.Monthly)]
    public void Only_ES_Daily_can_be_published(string root, TimeFrameType horizon)
    {
        var p = Portfolio() with { Scope = new() { Root = root, Horizon = horizon } };
        Assert.Contains(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p), 1), x => x.Path == "Scope");
    }

    [Fact]
    public void Portfolio_rejects_live_route_multiple_contracts_and_missing_exact_dependencies()
    {
        var p = Portfolio();
        Assert.Empty(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p), 1));
        Assert.False(p.Enabled);
        Assert.NotEmpty(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p with { Environment = BrokerEnvironment.Live }), 1));
        Assert.NotEmpty(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p with { MaximumContracts = 2 }), 1));
        Assert.NotEmpty(Model(ParameterSchemaRegistry.EsDailyPortfolioComponent).ValidateTyped(ParameterSetValue.From(p with { Guard = null }), 1));
    }

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public void Each_strategy_has_exact_researched_windows_and_fixed_full_threshold_trail(EsDailyStrategyKind kind)
    {
        var windows = kind switch
        {
            EsDailyStrategyKind.MorningBull => new[] { new EsDailyWindow(570, 660) },
            EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)],
            _ => [new(810, 900), new(900, 945)]
        };
        var p = new EsDailyStrategyParameterSet { ParameterSetId = Guid.NewGuid(), Kind = kind, EntryWindows = windows };
        var model = Model(ParameterSchemaRegistry.EsDailyStrategyComponent);
        Assert.Empty(model.ValidateTyped(ParameterSetValue.From(p), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { TrailFraction = .5m }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { DetectorPolicy = "Symmetric" }), 1));
    }

    [Fact]
    public void H2_rule_versions_cannot_silently_change_the_tested_filter()
    {
        var p = new EsDailyFailureFilterParameterSet { ParameterSetId = Guid.NewGuid() };
        var model = Model(ParameterSchemaRegistry.EsDailyFailureFilterComponent);
        Assert.Empty(model.ValidateTyped(ParameterSetValue.From(p), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { PriorSessions = 20 }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { InsufficientHistoryKeepsBaseline = false }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { FadeEfficiencyCutoff = double.NaN }), 1));
    }

    [Fact]
    public void Guard_requires_prior_six_months_and_committed_causal_evidence()
    {
        var p = new EsDailyMorningGuardParameterSet
        {
            ParameterSetId = Guid.NewGuid(), ForecastMonth = new(2026, 11, 1), HistoryStart = new(2026, 5, 1), HistoryEndExclusive = new(2026, 11, 1),
            HistoryFenceHash = new('b', 64), CalculationEventId = Guid.NewGuid(), HistoryWaves = 50, Signal15Samples = 40,
            MaximumEvidenceNs = 1793404800000000000, AtrQ40 = .6, EfficiencyQ40 = .1, VwapQ80 = .5, RthReturnQ80 = 1, DownsideQ60 = .15
        };
        var model = Model(ParameterSchemaRegistry.EsDailyMorningGuardComponent);
        Assert.Empty(model.ValidateTyped(ParameterSetValue.From(p), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { CalculationEventId = Guid.Empty }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { HistoryEndExclusive = new(2026, 12, 1) }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { MaximumEvidenceNs = long.MaxValue }), 1));
        Assert.NotEmpty(model.ValidateTyped(ParameterSetValue.From(p with { ForecastMonth = new(1, 2, 1) }), 1));
    }

    [Fact]
    public void Only_complete_portfolio_is_assignable_and_ownership_is_bound_into_identity()
    {
        var p = Portfolio(); var value = ParameterSetValue.From(p);
        var version = new ParameterSetVersion(new(p.ParameterSetId, p.Version, value.ComponentCode, ParameterValueCodec.Hash(value)),
            "ES", "Isolated", 1, ParameterVersionStatus.Published, string.Empty, DateTime.UtcNow, "Test") { Parameters = value };
        var scope = EsDailyParameterScopeModel.Create(p.AccountAlias, p.FundId, p.PortfolioId);
        ParameterAssignmentPolicyModel.Validate(scope, version);
        Assert.NotEqual(EsDailyParameterScopeModel.AssignmentId(scope), EsDailyParameterScopeModel.AssignmentId(EsDailyParameterScopeModel.Create("Other", p.FundId, p.PortfolioId)));
        Assert.Throws<ArgumentException>(() => ParameterAssignmentPolicyModel.Validate(EsDailyParameterScopeModel.Create("Other", p.FundId, p.PortfolioId), version));
        Assert.Throws<ArgumentException>(() => EsDailyParameterScopeModel.Validate(scope with { TargetHorizon = TimeFrameType.Weekly }));
        Assert.Throws<ArgumentException>(() => ParameterAssignmentPolicyModel.AssignmentId(scope with { ComponentCode = ParameterSchemaRegistry.EsDailyStrategyComponent }));
    }
}
