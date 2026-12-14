using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ServiceApi;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

namespace TomasAI.IFM.Domain.Application.UnitTests;

/// <summary>Current Core consumes one fresh owning bundle. The v43 fan-out helper tests are archived separately.</summary>
public sealed class EsDailyAssignedBundleConsumptionTests
{
    static readonly DateTime At = new(2026, 11, 2, 14, 0, 0, DateTimeKind.Utc);
    sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => At; }
    static ParameterSetVersion Published(ParameterSetValue value) => new(
        new(value.SetId, value.Version, value.ComponentCode, ParameterValueCodec.Hash(value)), "Bundle fixture", "Not trading evidence", 1,
        ParameterVersionStatus.Published, "", At.AddDays(-1), "test", At.AddDays(-1)) { Parameters = value };
    sealed class Fixture
    {
        internal readonly IParameterSetsApi Api = Substitute.For<IParameterSetsApi>();
        internal readonly IActorService Actors = Substitute.For<IActorService>();
        internal readonly IEventSourceActorDbContext Source = Substitute.For<IEventSourceActorDbContext>();
        internal readonly IActorSupervisor Supervisor = Substitute.For<IActorSupervisor>();
        internal readonly ParameterSetVersion Root;
        internal readonly ParameterSetVersion[] Children;
        internal readonly EsDailyPortfolioParameterSet Portfolio;
        internal readonly EsDailySessionCoordinator Coordinator;
        internal AssignedEsDailyPublicationBundle Bundle;
        internal ServiceResult<AssignedEsDailyPublicationBundle>? Override;
        internal DateOnly Date = new(2026, 11, 2);
        internal int Reads;
        internal Fixture()
        {
            var strategies = EsDailyPolicyIds.LegacyKinds.Select(kind => Published(ParameterSetValue.From(new EsDailyStrategyParameterSet
            {
                ParameterSetId = Guid.NewGuid(), Version = 1, Kind = kind,
                EntryWindows = kind switch { EsDailyStrategyKind.MorningBull => [new(570, 660)],
                    EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)], _ => [new(810, 900), new(900, 945)] }
            }))).ToArray();
            var filter = Published(ParameterSetValue.From(new EsDailyFailureFilterParameterSet { ParameterSetId = Guid.NewGuid(), Version = 1 }));
            var guard = Published(ParameterSetValue.From(new EsDailyMorningGuardParameterSet
            {
                ParameterSetId = Guid.NewGuid(), Version = 1, ForecastMonth = new(2026, 11, 1),
                HistoryStart = new(2026, 5, 1), HistoryEndExclusive = new(2026, 11, 1), HistoryFenceHash = new('a', 64),
                CalculationEventId = Guid.NewGuid(), HistoryWaves = 20, Signal15Samples = 19, MaximumEvidenceNs = 1793404800000000000,
                AtrQ40 = .6, EfficiencyQ40 = .1, VwapQ80 = .5, RthReturnQ80 = 1, DownsideQ60 = .15
            }));
            Children = strategies.Concat([filter, guard]).ToArray();
            Portfolio = new() { ParameterSetId = Guid.NewGuid(), Version = 1, Enabled = true, AccountAlias = "IsolatedES", FundId = 101,
                PortfolioId = 7, Strategies = strategies.Select(x => x.Reference).ToArray(), Filter = filter.Reference, Guard = guard.Reference };
            Root = Published(ParameterSetValue.From(Portfolio));
            var scope = EsDailyParameterScopeModel.Create("IsolatedES", 101, 7);
            var assignment = new ParameterAssignmentRevision(Guid.NewGuid(), scope, 1, Root.Reference, true,
                ParameterApplicationPolicy.NextOperation, At.AddDays(-1), "test");
            Bundle = new(assignment, Root, Children);
            Api.AssignedEsDailyBundleAsync(scope, Arg.Any<CancellationToken>()).Returns(_ =>
            { Reads++; return Task.FromResult(Override ?? new ServiceOk<AssignedEsDailyPublicationBundle>(Bundle)); });
            Coordinator = new(Api, Actors, new(Source), Substitute.For<IMarketSessionCalendar>(), new Clock(), Supervisor, new(Source, Substitute.For<IDbContextFactory>()));
        }
        internal async Task<EsDailySessionDefinition?> ResolveAsync()
        {
            await ActorSystemBootstrap.For(Supervisor).ActivateAsync(default);
            return await Coordinator.ResolveAsync("IsolatedES", 101, 7, "ES20261218", Date, default);
        }
        internal void AssertOnlyFreshBundleCalls() => Assert.All(Api.ReceivedCalls(), call => Assert.Equal(nameof(IParameterSetsApi.AssignedEsDailyBundleAsync), call.GetMethodInfo().Name));
        internal async Task AssertValidBundleReachedActivationBoundary()
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync());
            Assert.Equal("ES_DAILY.ASSIGNED_DEPLOYMENT_MISSING", failure.Message);
        }
    }

    [Fact]
    public async Task Exact_bundle_preserves_strategy_filter_guard_order_and_uses_no_legacy_parameter_reads()
    {
        var fixture = new Fixture(); await fixture.AssertValidBundleReachedActivationBoundary();
        Assert.Equal(fixture.Portfolio.Strategies.Concat([fixture.Portfolio.Filter!, fixture.Portfolio.Guard!]), fixture.Bundle.Children.Select(row => row.Reference));
        Assert.IsType<EsDailyMorningGuardParameterValue>(fixture.Bundle.Children[^1].Parameters);
        Assert.Equal(1, fixture.Reads); fixture.AssertOnlyFreshBundleCalls();
    }
    [Fact]
    public async Task Disabled_assignment_never_falls_back_or_touches_session_business()
    {
        var fixture = new Fixture(); fixture.Bundle = fixture.Bundle with { Assignment = fixture.Bundle.Assignment! with { Enabled = false } };
        Assert.Null(await fixture.ResolveAsync()); Assert.Equal(1, fixture.Reads);
        fixture.AssertOnlyFreshBundleCalls(); Assert.Empty(fixture.Source.ReceivedCalls()); Assert.Empty(fixture.Actors.ReceivedCalls());
    }
    [Theory]
    [InlineData(AssignedEsDailyBundleFailure.AssignmentOwnerUnavailable, "ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE")]
    [InlineData(AssignedEsDailyBundleFailure.ParameterOwnerUnavailable, "ES_DAILY.PARAMETER_OWNER_UNAVAILABLE")]
    [InlineData(AssignedEsDailyBundleFailure.ExactPublicationMissing, "ES_DAILY.EXACT_PUBLICATION_MISSING")]
    [InlineData(AssignedEsDailyBundleFailure.AssignedOwnershipMismatch, "ES_DAILY.ASSIGNED_OWNERSHIP_MISMATCH")]
    public async Task Owning_first_failure_disposition_is_preserved_without_fallback(AssignedEsDailyBundleFailure failure, string expected)
    {
        var fixture = new Fixture(); fixture.Bundle = fixture.Bundle with { Failure = failure };
        Assert.Equal(expected, (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        fixture.AssertOnlyFreshBundleCalls(); Assert.Empty(fixture.Source.ReceivedCalls()); Assert.Empty(fixture.Actors.ReceivedCalls());
    }
    [Fact]
    public async Task Failed_bundle_owner_cannot_use_a_stale_prior_success()
    {
        var fixture = new Fixture(); await fixture.AssertValidBundleReachedActivationBoundary(); fixture.Source.ClearReceivedCalls();
        fixture.Override = new ServiceFailed<AssignedEsDailyPublicationBundle>(999, "owner unavailable");
        Assert.Equal("ES_DAILY.ASSIGNMENT_OWNER_UNAVAILABLE", (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        Assert.Equal(2, fixture.Reads); fixture.AssertOnlyFreshBundleCalls(); Assert.Empty(fixture.Source.ReceivedCalls());
    }
    [Fact]
    public async Task Changed_assignment_reference_does_not_accept_the_old_root()
    {
        var fixture = new Fixture(); fixture.Bundle = fixture.Bundle with { Assignment = fixture.Bundle.Assignment! with { Reference = fixture.Root.Reference with { Version = 2 } } };
        Assert.Equal("ES_DAILY.EXACT_PUBLICATION_MISSING", (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        Assert.Empty(fixture.Source.ReceivedCalls()); fixture.AssertOnlyFreshBundleCalls();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task Every_child_retirement_is_freshly_rejected_before_session_processing(int changed)
    {
        var fixture = new Fixture(); await fixture.AssertValidBundleReachedActivationBoundary(); fixture.Source.ClearReceivedCalls();
        var children = fixture.Children.ToArray(); children[changed] = children[changed] with { RetiredAtUtc = At };
        fixture.Bundle = fixture.Bundle with { Children = children };
        Assert.Equal("ES_DAILY.BUNDLE_PUBLISHED_EVIDENCE_INVALID", (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        Assert.Equal(2, fixture.Reads); Assert.Empty(fixture.Source.ReceivedCalls()); Assert.Empty(fixture.Actors.ReceivedCalls()); fixture.AssertOnlyFreshBundleCalls();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Changed_child_reference_or_payload_cannot_skip_existing_bundle_validation(bool reference)
    {
        var fixture = new Fixture(); var children = fixture.Children.ToArray();
        children[0] = reference ? children[0] with { Reference = children[0].Reference with { SetId = Guid.NewGuid() } }
            : children[0] with { Parameters = ParameterSetValue.From(((EsDailyStrategyParameterValue)children[0].Parameters!).Value with { TrailFraction = .5m }) };
        fixture.Bundle = fixture.Bundle with { Children = children };
        Assert.Equal(reference ? "ES_DAILY.BUNDLE_EXACT_VERSION_MISSING" : "ES_DAILY.BUNDLE_PUBLISHED_EVIDENCE_INVALID",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        Assert.Empty(fixture.Source.ReceivedCalls()); Assert.Empty(fixture.Actors.ReceivedCalls());
    }
    [Fact]
    public async Task New_month_requires_genuine_monthly_history_instead_of_reusing_the_old_guard()
    {
        var fixture = new Fixture(); fixture.Date = new(2026, 12, 2);
        Assert.Equal("ES_DAILY.MONTHLY_HISTORY_MISSING", (await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ResolveAsync())).Message);
        Assert.Equal(1, fixture.Reads); Assert.Empty(fixture.Actors.ReceivedCalls()); fixture.AssertOnlyFreshBundleCalls();
    }
}
