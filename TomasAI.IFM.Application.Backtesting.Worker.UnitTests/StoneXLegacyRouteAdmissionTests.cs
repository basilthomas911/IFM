using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

/// <summary>Admission-only tests. No host, database, broker or financial effect is started.</summary>
public sealed class StoneXLegacyRouteAdmissionTests
{
    static readonly DateTime Now = new(2026, 11, 4, 14, 35, 0, DateTimeKind.Utc);
    sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(Now); }

    static EsDailyExecutionGrant Grant(int count = 15) => new()
    {
        GrantId = Guid.NewGuid(), OwnerGeneration = Guid.NewGuid(), PortfolioId = 101, FundId = 701,
        AccountAlias = "STONEX", Lane = "Emulator/STONEX/ES/Daily", ExactContract = "ES20261218",
        CommittedEventId = 1, GrantRevision = 1, PolicyHash = new('a', 64), AvailableCash = 250000,
        ValidUntilUtc = Now.AddHours(1), CapitalPolicy = new(), Envelope = new() { GrossContracts = count, PositionSlots = 1 }
    };

    [Fact]
    public void Legacy_null_profile_and_one_contract_keep_existing_admission()
    {
        EsDailyLegacyRouteAdmission.Require(null);
        Assert.True(EsDailyLegacyRouteAdmission.Supports(null));
    }

    [Theory]
    [InlineData(EsDailyCapitalPolicy.StoneXVersion)]
    [InlineData("Unknown.ExplicitProfile")]
    public void Explicit_profile_is_rejected_before_legacy_setup(string profile)
    {
        var error = Assert.Throws<InvalidDataException>(() => EsDailyLegacyRouteAdmission.Require(profile));
        Assert.Equal(EsDailyLegacyRouteAdmission.UnsupportedReason, error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(15)]
    public void Lost_profile_cannot_silently_admit_a_multi_contract_legacy_plan(int count)
        => Assert.Throws<InvalidDataException>(() => EsDailyLegacyRouteAdmission.Require(null, count));

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void Non_snapshot_producer_rejects_StoneX_even_when_funded_for_only_one_contract(int count)
    {
        var grant = Grant(count); var permit = new EsDailyExecutionHostPermit();
        var producer = new EsDailyExecutionCommandProducer(permit, new Clock());
        producer.Publish(grant, new() { CoverageComplete = true, BrokerOwnerEpoch = 1, SnapshotRevision = 1, ObservedAtUtc = Now }, permit);
        // A rejected profile must not even dereference or serialize the legacy calculation.
        Assert.False(producer.TryCreateOpening(null!, EsDailyExecutionPolicy.MorningBear, out var command, out var reason));
        Assert.Null(command); Assert.Equal(EsDailyLegacyRouteAdmission.UnsupportedReason, reason);
    }

    [Fact]
    public void Blocking_legacy_opening_does_not_block_a_fresh_matched_StoneX_reduction()
    {
        var grant = Grant(); var permit = new EsDailyExecutionHostPermit();
        var producer = new EsDailyExecutionCommandProducer(permit, new Clock());
        producer.Publish(grant, new() { CoverageComplete = true, BrokerOwnerEpoch = 1, SnapshotRevision = 1,
            ObservedAtUtc = Now, Contract = grant.ExactContract, SignedPosition = -15,
            TradeId = 1, PositionGeneration = Guid.NewGuid(), ConfirmedCash = 250000 }, permit);
        Assert.True(producer.TryCreateReduction(Guid.NewGuid(), EsDailyExecutionPolicy.MorningBear, 1, 6000, 1, out var command));
        Assert.Equal(1, command!.Proposal!.SignedQuantity);
    }

    static EsDailyPortfolioRiskEvaluator Evaluator(EsDailyExecutionGrant grant)
    {
        var published = Enum.GetValues<EsDailyExecutionPolicy>().Select(strategy =>
        {
            var kind = Enum.Parse<EsDailyStrategyKind>(strategy.ToString()); var key = EsDailyPolicyIds.ExecutionDeployment(kind);
            var policy = RiskParameterSet.Default(TimeFrameType.Daily) with
            {
                SchemaVersion = 2, Version = 2, MaximumUnits = 1, ParameterSetId = Guid.NewGuid(),
                FeePerGrossContract = 1m, FuturesLossBasis = EsDailyStopRiskPolicy.Basis,
                FuturesRoundTripCommissionUsd = 2m, FuturesExecutionAllowanceTicks = 2
            };
            return new EsDailyPublishedPortfolioRiskPolicy(strategy, 1, policy.Serialize(), policy.Hash(),
                new(101, 701, key, "ES", 250000, 250000, 100000, [], [], Now, Now.AddHours(1), "Emulator"),
                new() { AuthorityEpoch = 1, DeploymentKey = key, ValidUntilUtc = Now.AddHours(1) });
        }).ToArray();
        return new(grant.GrantId, grant.OwnerGeneration, grant.PolicyHash, published);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void Independent_risk_owner_refuses_legacy_input_under_a_StoneX_grant_before_decoding(int count)
    {
        var grant = Grant(count);
        var result = Evaluator(grant).Calculate(grant, new() { RiskCalculationInput = [0xc0] }, Now);
        Assert.False(result.Approved); Assert.Equal(EsDailyLegacyRouteAdmission.UnsupportedReason, result.Reason);
    }

    [Fact]
    public void Snapshot_input_is_not_redirected_into_the_legacy_profile_gate()
    {
        var grant = Grant();
        var result = Evaluator(grant).Calculate(grant, new() { RiskCalculationInput = Encoding.ASCII.GetBytes("IFM.ESDAILY.SNAPSHOT.RISK.v1\n{}") }, Now);
        Assert.False(result.Approved); // Still malformed; ordinary snapshot checks must reject it.
        Assert.NotEqual(EsDailyLegacyRouteAdmission.UnsupportedReason, result.Reason);
    }

    [Fact]
    public async Task Legacy_result_export_rejects_a_lost_profile_using_actual_grant_quantity()
    {
        var grant = Grant(15) with { CapitalPolicy = null };
        await AssertResultExportRejected(grant);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public async Task Legacy_result_export_refuses_StoneX_before_reading_any_source_event(int count)
    {
        await AssertResultExportRejected(Grant(count));
    }

    static async Task AssertResultExportRejected(EsDailyExecutionGrant grant)
    {
        var evidence = new EsDailySingleActorEvidence(grant, new(Guid.NewGuid(), new(2026, 11, 4), grant.ExactContract, "unit"),
            default!, [], new(grant.AccountAlias, 1, 1, 1, 0,
                new(grant.AccountAlias, "USD", 250000, 250000, true, true, 1, Now, []), [], [], [], []), [], null, false);
        var reader = new ReplaySingleActorTradeSource(() => evidence, null!, 101, 701, grant.AccountAlias);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(new(Now), default));
        Assert.Equal(EsDailyLegacyRouteAdmission.UnsupportedReason, error.Message);
    }
}
