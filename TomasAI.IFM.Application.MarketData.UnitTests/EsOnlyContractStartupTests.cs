using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.Workloads;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class EsOnlyContractStartupTests
{
    static readonly DateOnly Date = new(2027, 1, 4);

    [Theory]
    [InlineData(TradingWorkloadPolicy.FullProfile, true, true)]
    [InlineData(TradingWorkloadPolicy.DailyFuturesProfile, false, true)]
    [InlineData(TradingWorkloadPolicy.EsOnlyProfile, false, false)]
    public void Workload_explicitly_selects_roots_and_services(string profile, bool options, bool vx)
    {
        var policy = TradingWorkloadPolicy.Parse(profile);
        Assert.Equal(options, policy.IncludesOptions);
        Assert.Equal(vx, policy.IncludesVx);
        Assert.Equal(vx ? new[] { "ES", "VX" } : ["ES"], policy.FuturesRoots);
        Assert.Equal(options, policy.RunsService("OptionChainBackgroundUpdater"));
        Assert.Equal(vx, policy.RunsService("VxBootstrapPriceService"));
        Assert.Equal(vx, policy.RunsService("InstrumentDefinitionMaintenance"));
        Assert.True(policy.RunsService("TradeFeedRecoveryStartupService"));
        Assert.True(policy.RunsService("PositionEndOfDayRecoveryWorker"));
        Assert.True(policy.IncludesFuturesRoot("es"));
    }

    [Fact]
    public void Live_es_scope_does_not_require_replay_clock_or_accept_vx()
    {
        RequiredFuturesContractSet.LiveEsOnly.Require([Es()], TimeProvider.System);
        Assert.False(RequiredFuturesContractSet.LiveEsOnly.IsReplayEsDaily);
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.ReplayEsDaily.Require([Es()], TimeProvider.System));
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.EsAndVx.Require([Es()], TimeProvider.System));
        Assert.Throws<InvalidOperationException>(() => RequiredFuturesContractSet.LiveEsOnly.Require([Es(), Vx()], TimeProvider.System));
    }

    [Fact]
    public async Task Startup_ignores_expired_vx_rows_and_returns_only_es()
    {
        var store = Substitute.For<IFuturesContractRolloverStore>();
        var api = Substitute.For<IMarketDataApi>();
        var es = Es();
        store.GetFuturesContractRolloversAsync(Arg.Any<CancellationToken>()).Returns([
            Rollover(es), Rollover(Vx())]);
        store.GetFuturesRolloverSetAsync("ES", Arg.Any<CancellationToken>()).Returns([es]);
        using var startup = new FuturesContractRolloverStartupCheck(api, store, TimeProvider.System, Options(), workload: TradingWorkloadPolicy.EsOnly);

        var result = await startup.ExecuteAsync(Date);

        Assert.Equal("ES", Assert.Single(result).Symbol);
        await store.Received(1).EnsureFuturesContractRolloverRowsAsync(
            Arg.Is<IReadOnlyCollection<string>>(roots => roots.Count == 1 && roots.Single() == "ES"),
            Arg.Any<DateTime>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await store.DidNotReceive().GetFuturesRolloverSetAsync("VX", Arg.Any<CancellationToken>());
        await api.DidNotReceive().UpdateFuturesTermStructureContractsAsync("VX", Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Startup_still_refreshes_es_when_rollover_is_due()
    {
        var store = Substitute.For<IFuturesContractRolloverStore>();
        var api = Substitute.For<IMarketDataApi>();
        var es = Es();
        store.GetFuturesContractRolloversAsync(Arg.Any<CancellationToken>()).Returns(
            new FuturesContractRolloverReadModel[] { Rollover(es) with { NextRolloverDate = Date } },
            new FuturesContractRolloverReadModel[] { Rollover(es) });
        store.GetFuturesRolloverSetAsync("ES", Arg.Any<CancellationToken>()).Returns([es]);
        using var startup = new FuturesContractRolloverStartupCheck(api, store, TimeProvider.System, Options(), workload: TradingWorkloadPolicy.EsOnly);

        await startup.ExecuteAsync(Date);

        await api.Received(1).UpdateOnTheRunFuturesContractAsync("ES", Date, Arg.Any<CancellationToken>());
        await api.DidNotReceiveWithAnyArgs().UpdateFuturesTermStructureContractsAsync(default!, default, default);
    }

    [Fact]
    public async Task Authority_reconciles_and_reuses_es_without_discovering_or_modifying_vx()
    {
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        catalog.GetFuturesContractsBySymbolAsync("ES", Arg.Any<CancellationToken>()).Returns([Es()]);
        var discovery = Substitute.For<ICurrentFuturesContractDiscovery>();
        var store = new InMemoryMarketDataServiceStore();
        var registry = Substitute.For<IDatabentoContractRegistrationRegistry>();
        using (var full = new DatabentoContractAuthority(store, FullCatalog(), registry, TimeProvider.System))
            await full.ReconcileAsync(new(2026, 11, 1), "seed-full", default);
        var vxBefore = (await store.ListAssignmentsAsync()).Where(x => x.RootSymbol == "VX").ToArray();
        registry.ClearReceivedCalls();
        using var authority = new DatabentoContractAuthority(store, catalog, registry, TimeProvider.System, discovery, TradingWorkloadPolicy.EsOnly);

        var first = await authority.ReconcileAsync(Date, "es-only", default);
        var second = await authority.ReconcileAsync(Date, "repeat", default);

        Assert.Equal("ES", Assert.Single(first).RootSymbol);
        Assert.Equal(first, second);
        Assert.Equal(vxBefore, (await store.ListAssignmentsAsync()).Where(x => x.RootSymbol == "VX"));
        await catalog.DidNotReceive().GetFuturesContractsBySymbolAsync("VX", Arg.Any<CancellationToken>());
        await discovery.DidNotReceiveWithAnyArgs().EnsureEligibleAsync(default!, default, default, default);
        registry.DidNotReceive().ReplaceFuturesRolloverSet("VX", Arg.Any<IReadOnlyCollection<FuturesContractV3ReadModel>>());
    }

    [Fact]
    public async Task Managed_preparation_and_getters_do_not_activate_or_expose_stale_vx()
    {
        var registry = Substitute.For<IDatabentoContractRegistrationRegistry>();
        registry.TryGetOnTheRunFuturesContract("ES", out Arg.Any<FuturesContractV3ReadModel>()).Returns(call => { call[1] = Es(); return true; });
        var authority = Substitute.For<IDatabentoContractAuthority>();
        await using var api = new DatabentoMarketDataApi(Substitute.For<IDatabentoMarketDataEpochFactory>(), new(),
            contractRegistry: registry, contractAuthority: authority, workload: TradingWorkloadPolicy.EsOnly);

        Assert.Equal("ES", Assert.Single(await api.PrepareSessionAsync(Date)).Symbol);
        Assert.False(api.TryGetOnTheRunFuturesContract("VX", out _));
        Assert.False(api.TryGetFuturesTermStructureContracts("VX", out _));
        await Assert.ThrowsAsync<NotSupportedException>(() => api.UpdateOnTheRunFuturesContractAsync("VX", Date));
        await Assert.ThrowsAsync<NotSupportedException>(() => api.UpdateFuturesTermStructureContractsAsync("VX", Date));
        registry.DidNotReceive().TryGetFuturesTermStructureContracts("VX", out Arg.Any<FuturesTermStructureContracts>());
    }

    [Fact]
    public async Task Authority_rolls_expired_es_to_next_quarter_without_touching_preserved_vx()
    {
        var store = new InMemoryMarketDataServiceStore();
        var registry = Substitute.For<IDatabentoContractRegistrationRegistry>();
        var oldCatalog = FullCatalog();
        oldCatalog.GetFuturesContractsBySymbolAsync("ES", Arg.Any<CancellationToken>()).Returns([
            Es() with { ContractId="ES20261218", LocalSymbol="ESZ6", LastTradeDate=new(2026,12,18) }]);
        using (var full = new DatabentoContractAuthority(store, oldCatalog, registry, TimeProvider.System))
            await full.ReconcileAsync(new(2026,11,1), "previous", default);
        var vxBefore = (await store.ListAssignmentsAsync()).Where(x => x.RootSymbol == "VX").ToArray();
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        catalog.GetFuturesContractsBySymbolAsync("ES", Arg.Any<CancellationToken>()).Returns([Es()]);
        using var authority = new DatabentoContractAuthority(store, catalog, registry, TimeProvider.System, workload: TradingWorkloadPolicy.EsOnly);

        var result = await authority.ReconcileAsync(Date, "rollover", default);

        var es = Assert.Single(result);
        Assert.Equal("ES20270319", es.ContractId);
        Assert.Equal(2, es.RowVersion);
        Assert.Equal(vxBefore, (await store.ListAssignmentsAsync()).Where(x => x.RootSymbol == "VX"));
        await catalog.DidNotReceive().GetFuturesContractsBySymbolAsync("VX", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Disabled_vx_discovery_is_rejected_before_reading_any_catalog_or_definitions()
    {
        var definitions = Substitute.For<IInstrumentDefinitionStore>();
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        var publisher = Substitute.For<IDiscoveredFuturesContractPublisher>();
        var discovery = new StoredFuturesContractDiscovery(definitions, catalog, publisher,
            TimeProvider.System, TradingWorkloadPolicy.EsOnly);

        await Assert.ThrowsAsync<NotSupportedException>(() => discovery.EnsureEligibleAsync("VX", Date, 2, default));

        await catalog.DidNotReceiveWithAnyArgs().GetFuturesContractsBySymbolAsync(default!, default);
        await definitions.DidNotReceiveWithAnyArgs().GetSnapshotAsync(default);
        await publisher.DidNotReceiveWithAnyArgs().PublishAsync(default!, default);
    }

    [Fact]
    public async Task Es_discovery_pages_only_glbx_even_when_stored_snapshot_contains_cfe()
    {
        var definitions = Substitute.For<IInstrumentDefinitionStore>();
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        var publisher = Substitute.For<IDiscoveredFuturesContractPublisher>();
        var snapshot = Guid.NewGuid(); var at = DateTimeOffset.UtcNow;
        var publishedRows = new List<FuturesContractV3ReadModel>();
        catalog.GetFuturesContractsBySymbolAsync("ES", Arg.Any<CancellationToken>()).Returns(_ => publishedRows.ToArray());
        publisher.PublishAsync(Arg.Any<FuturesContractV3ReadModel>(), Arg.Any<CancellationToken>()).Returns(call => {
            publishedRows.Add(call.Arg<FuturesContractV3ReadModel>()); return Task.CompletedTask; });
        definitions.GetSnapshotAsync(Arg.Any<CancellationToken>()).Returns(
            new InstrumentDefinitionSnapshot(snapshot, at.UtcDateTime, 1, ["GLBX.MDP3", "XCBF.PITCH"]));
        definitions.GetSelectionPageAsync(Arg.Any<InstrumentDefinitionPageRequest>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(
            new InstrumentDefinitionPage(snapshot, at.UtcDateTime, [new() {
                SnapshotId=snapshot, Dataset="GLBX.MDP3", Root="ES", InstrumentClass="F", PublisherId=1, InstrumentId=22,
                RawSymbol="ESH7", Exchange="CME", Currency="USD", Multiplier=50m, TickSize=.25m,
                ExpirationUtc=new(2027,3,19,14,30,0,TimeSpan.Zero), DefinitionTimestampUtc=at.AddDays(-1),
                DefinitionDigest=new('a',64), RawDefinitionReference="fixture:verified-definition" }], null));
        var discovery = new StoredFuturesContractDiscovery(definitions, catalog, publisher,
            TimeProvider.System, TradingWorkloadPolicy.EsOnly);

        await discovery.EnsureEligibleAsync("ES", Date, 1, default);

        await definitions.Received(1).GetSelectionPageAsync(
            Arg.Is<InstrumentDefinitionPageRequest>(request => request.Dataset=="GLBX.MDP3" && request.Root=="ES" && !request.Options),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await definitions.DidNotReceive().GetSelectionPageAsync(
            Arg.Is<InstrumentDefinitionPageRequest>(request => request.Dataset=="XCBF.PITCH"),
            Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await publisher.Received(1).PublishAsync(Arg.Is<FuturesContractV3ReadModel>(contract => contract.ContractId=="ES20270319"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unqualified_managed_epoch_start_and_reset_fail_before_factory_or_lifecycle_io()
    {
        var factory = Substitute.For<IDatabentoMarketDataEpochFactory>();
        var resets = 0;
        await using var api = new DatabentoMarketDataApi(factory, new(), resetMarketData: (_, _, _) => {
            resets++; return Task.CompletedTask; }, workload: TradingWorkloadPolicy.EsOnly);

        await Assert.ThrowsAsync<NotSupportedException>(() => api.StartAsync(Date));
        await Assert.ThrowsAsync<NotSupportedException>(() => api.ResetMarketDataAsync(Date, Guid.NewGuid()));

        factory.DidNotReceiveWithAnyArgs().Create(default);
        Assert.Equal(0, resets);
    }

    static DatabentoMarketDataRuntimeOptions Options() => new() {
        FeedOptions = DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development, "GLBX.MDP3") with { DataSource = FeedDataSourceMode.DatabentoLive }, Contracts = [] };
    static FuturesContractV3ReadModel Es() => new("ES20270319", "ES March", "ES", "ESH7", "FUT", "USD", "CME", "50", new(2027, 3, 19), true, true);
    static FuturesContractV3ReadModel Vx() => new("VX20261216", "VX December", "VX", "VXZ6", "FUT", "USD", "CFE", "1000", new(2026, 12, 16), true, true);
    static FuturesContractRolloverReadModel Rollover(FuturesContractV3ReadModel c) => new() { Symbol = c.Symbol, ContractId = c.ContractId, NextRolloverDate = c.LastTradeDate, CreatedBy = "fixture", CreatedOn = System.DateTime.UtcNow };
    static ICurrentFuturesContractCatalog FullCatalog()
    {
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        catalog.GetFuturesContractsBySymbolAsync("ES", Arg.Any<CancellationToken>()).Returns([Es()]);
        catalog.GetFuturesContractsBySymbolAsync("VX", Arg.Any<CancellationToken>()).Returns([Vx(), Vx() with { ContractId="VX20270120", LocalSymbol="VXF7", LastTradeDate=new(2027,1,20) }]);
        return catalog;
    }
}
