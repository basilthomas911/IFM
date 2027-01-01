using System.Collections.Immutable;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class EsDailyNonfinancialLiveCompositionTests
{
    static readonly DateOnly Date = new(2026, 11, 9);
    const string Contract = "ES20261218", Namespace = "IN04.Isolated.Tests", Scope = "SourceOnly";
    sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-11-09T14:30:00Z", global::System.Globalization.CultureInfo.InvariantCulture); }
    static IConfiguration Configuration(bool financial = false) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    { ["AppSettings:EsDailySnapshot:Namespace"] = Namespace, ["AppSettings:EsDailySnapshot:EvaluationScopeId"] = Scope,
      ["AppSettings:EsDailySnapshot:FinancialExecutionEnabled"] = financial.ToString() }).Build();
    static ServiceCollection Services()
    {
        var services = new ServiceCollection(); services.AddLogging();
        services.AddSingleton<TimeProvider>(new Clock()); services.AddSingleton<IMarketSessionCalendar>(new CmeFuturesMarketSessionCalendar());
        return services;
    }
    static EsDailySnapshotCaptureTrigger Trigger(string ns = Namespace, string contract = Contract, DateOnly? date = null, long cut = 100) =>
        new(ns, Scope, Guid.NewGuid(), EventNs: cut, KnowledgeCutNs: cut,
            InstrumentFacts: EsDailyField<EsDailyInstrumentSession>.Present(new()
            { Contract = EsDailyField<string>.Present(contract), ValueDate = EsDailyField<string>.Present((date ?? Date).ToString("yyyy-MM-dd")) }));
    static EsDailyTypedWorkflowSession ColdSession()
    {
        var context = new EsDailyRuntimePreparedContext(Array.Empty<EsDailyStrategySnapshot>());
        return new(context, new EsDailyRuntimePreparedPolicies(context), () => 100);
    }

    [Fact] public void Normal_capture_does_not_implicitly_select_nonfinancial_runtime()
    {
        var services = Services(); services.AddEsDailySnapshotCapture(Configuration(), "Tests");
        using var provider = services.BuildServiceProvider();
        Assert.IsType<EsDailyUnavailableTypedLiveRuntimeProvider>(provider.GetRequiredService<IEsDailyTypedLiveRuntimeProvider>());
    }
    [Fact] public void Explicit_source_role_resolves_actual_fact_reader_and_consumer_without_financial_owners()
    {
        var services = Services(); services.AddEsDailyNonfinancialLiveSource(Configuration(), "IN04Qualification");
        EsDailyNonfinancialLiveCompositionGuard.RequireSourceOnly(services);
        using var provider = services.BuildServiceProvider();
        Assert.IsType<EsDailyTypedLiveSourceReader>(provider.GetRequiredService<IEsDailySnapshotSourceViewReader>());
        Assert.IsType<EsDailyNonfinancialOrderedSourceConsumer>(provider.GetRequiredService<IEsDailyOrderedSourceConsumer>());
        Assert.IsType<EsDailyNonfinancialLiveRuntimeProvider>(provider.GetRequiredService<IEsDailyTypedLiveRuntimeProvider>());
        Assert.Same(provider.GetRequiredService<IEsDailySnapshotIngress>(), provider.GetRequiredService<IEsDailyRealtimeSnapshotIngress>());
        Assert.Null(provider.GetService<EsDailyNativeIntake>()); Assert.Null(provider.GetService<EsDailyPaperOwner>());
        Assert.Null(provider.GetService<EsDailyTypedFinancialBinding>());
    }
    [Fact] public void Explicit_source_role_rejects_financial_flags_and_missing_scope()
    {
        Assert.Throws<InvalidOperationException>(() => Services().AddEsDailyNonfinancialLiveSource(Configuration(true), "IN04Qualification"));
        Assert.Throws<InvalidOperationException>(() => Services().AddEsDailyNonfinancialLiveSource(new ConfigurationBuilder().Build(), "IN04Qualification"));
    }
    [Fact] public async Task Startup_guard_rejects_financial_owner_added_after_source_registration_without_constructing_it()
    {
        var services = Services(); services.AddEsDailyNonfinancialLiveSource(Configuration(), "IN04Qualification");
        var constructed = false;
        services.AddSingleton<EsDailyNativeIntake>(_ => { constructed = true; throw new InvalidOperationException("Must not resolve a financial owner."); });
        using var provider = services.BuildServiceProvider();
        var first = provider.GetServices<IHostedService>().First();
        await Assert.ThrowsAsync<InvalidOperationException>(() => first.StartAsync(CancellationToken.None)); Assert.False(constructed);
    }
    [Fact] public void Cold_runtime_installation_fences_namespace_contract_date_and_session_identity()
    {
        var provider = new EsDailyNonfinancialLiveRuntimeProvider(new(128, 4 * 1024 * 1024, 100000), Namespace, Scope);
        Assert.Throws<InvalidOperationException>(() => provider.Install(Contract, Date, new(() => 100)));
        var session = ColdSession();
        provider.Install(Contract, Date, session); provider.Install(Contract, Date, session);
        var actual = provider.Read(Trigger()); Assert.NotNull(actual); Assert.False(actual!.FinancialExecutionEnabled);
        Assert.Equal(1, provider.InstalledSessions); Assert.Null(provider.Read(Trigger(ns: "Other")));
        Assert.Null(provider.Read(Trigger(contract: "ES20270319"))); Assert.Null(provider.Read(Trigger(date: Date.AddDays(1))));
        Assert.Throws<InvalidOperationException>(() => provider.Install(Contract, Date, ColdSession()));
        Assert.Throws<InvalidOperationException>(() => provider.Install("ES20270319", Date, session));
    }
    [Fact] public void Cached_auxiliary_publications_are_exact_scope_and_asof_only()
    {
        var memory = new EsDailyLiveAuxiliaryMemory();
        EsDailySnapshotAuxiliaryPublication Publication(long available, long effective, string ns = Namespace) =>
            new(ns, Scope, Contract, Date.ToString("yyyy-MM-dd"), "Actual.Owner", available, effective,
                ImmutableDictionary<EsDailyStrategyCode, EsDailySnapshotAuxiliaryTarget>.Empty);
        var eligible = Publication(90, 80); memory.Publish(eligible); memory.Publish(Publication(101, 80));
        memory.Publish(Publication(90, 101)); memory.Publish(Publication(90, 80, "Other"));
        Assert.Same(eligible, Assert.Single(memory.Read(Trigger()))); Assert.Empty(memory.Read(Trigger(cut: 79)));
    }
    sealed class SpyIngress : IEsDailySnapshotIngress
    {
        public EsDailySnapshotIngressRequest? Latest;
        public ValueTask<EsDailySnapshotIngressReceipt> ReceiveAsync(EsDailySnapshotIngressRequest request, CancellationToken cancellationToken = default)
        { Latest = request; return ValueTask.FromResult(new EsDailySnapshotIngressReceipt("Observed", 0, 0)); }
    }
    [Fact] public async Task Retained_original_command_authenticates_full_cursor_without_serializing_or_hashing()
    {
        var clock = new Clock(); var at = clock.GetUtcNow().UtcDateTime; var epoch = Guid.NewGuid();
        var cursor = new FuturesItiSourceCursor("GLBX.MDP3", 1, 10252, epoch, 1, 50, at, at);
        var raw = new EsMorningFrozenObservation { SourceId = Guid.NewGuid(), EventTimestampNanoseconds = (at.Ticks - DateTime.UnixEpoch.Ticks) * 100,
            Size = 1, TradeUsable = true, ContractVerified = true };
        var command = new GenerateFuturesItiSignalCommand(Contract, Date, TimeFrameType.Daily, at, 7469.50, 0)
        { CommandId = EsDailyNativeCommandFactory.SourceIdentity(Contract, Date, cursor), SourceCursor = cursor, InputsFrozen = true,
          MorningObservation = raw, StrategyDelivery = FuturesItiDeliveryOrigin.CaseFeedIntake };
        var memory = new EsDailyFactOnlyNativeMemory();
        var facts = new EsDailyFactOnlyNativeIntake(memory, new CmeFuturesMarketSessionCalendar(), clock, typedRuntime: true);
        await facts.ConsumeAsync([command], CancellationToken.None); Assert.Equal(0, facts.SourceFailures);
        var spy = new SpyIngress(); var bridge = new EsDailyLiveSnapshotIngress(spy, clock, Namespace, Scope, memory);
        var completion = new FuturesItiSignalGeneratedCompleteEvent { Id = Guid.NewGuid(), CommandId = command.CommandId,
            EntityId = command.EntityId, SourceCursor = cursor, CreatedOn = at, ReceivedOn = at, GeneratedOnUtc = at,
            StrategyDelivery = FuturesItiDeliveryOrigin.CaseFeedIntake };
        await bridge.ReceiveAsync(completion); Assert.Equal(epoch.ToString("D"), spy.Latest!.Trigger.SourceEpoch);
        Assert.Equal(1, spy.Latest.Trigger.SourceOrdinal);
        await bridge.ReceiveAsync(completion with { SourceCursor = cursor with { SourceSequence = 51 } });
        Assert.Null(spy.Latest!.Trigger.SourceEpoch); Assert.Null(spy.Latest.Trigger.SourceOrdinal);
        Assert.Contains("RetainedOriginalSourceConflict", spy.Latest.Trigger.TriggerFacts!.RawDiagnostic);
    }
}
