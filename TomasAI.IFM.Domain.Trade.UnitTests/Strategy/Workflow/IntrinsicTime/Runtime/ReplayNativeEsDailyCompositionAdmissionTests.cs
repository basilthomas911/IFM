using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Events;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Realtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Runtime;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;
using TomasAI.IFM.Framework.Serialization;

using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Worker.MarketData;
using TomasAI.IFM.TestSupport;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.Runtime;

public sealed class ReplayNativeEsDailyCompositionAdmissionTests
{
    [NativeTheory]
    [InlineData("ready", null)]
    [InlineData("stale", "StaleData")]
    [InlineData("closed", "Recovering")]
    [InlineData("foreign-generation", "Recovering")]
    public async Task Real_native_adapter_and_worker_admission_feed_normal_resident_composition_without_manufactured_health(string scenario, string? failure)
    {
        // Controlled routing fixture with a normal validated selector result;
        // this does not manufacture historical strategy/financial evidence.
        var at = new DateTime(2026, 11, 4, 14, 33, 0, DateTimeKind.Utc);
        var baseline = await CompositionFixture.Command(atUtc: at, contractId: "ES20261218");
        var view = baseline.WorkflowView with
        {
            DecisionRuntimeVersion = 0, CompositionDispatch = null, CompositionExecution = null, ExpiresAtUtc = at.AddMinutes(1),
            DailyFuturesEntry = new() { EsDaily = new() }
        };
        await using var native = new ReplayNativeFuturesApplicationFixture();
        await native.PrepareAsync(); await native.PublishAsync();
        await using var application = new ReplayFuturesApplicationServices(native.Catalog, native.Market, native.Clock,
            ReplayNativeFuturesApplicationFixture.Date, TimeSpan.FromSeconds(5));
        var market = new TomasAI.IFM.Application.MarketData.Rust.Api.RustMarketDataApi(application,
            new BoundHost(native.Clock), MarketDataRecoveryOwnership.FileReplay);
        var admissions = new DatasetWorkerAdmissionRegistry();
        await using var ownerAdmission = new ReplayDatasetAdmission(admissions, native.Clock, ReplayNativeFuturesApplicationFixture.Date, 7, application.BindDatasetAdmission);
        ownerAdmission.Admit(); await application.StartAsync(ReplayNativeFuturesApplicationFixture.Date);
        var admission = new DatasetWorkerAdmission("GLBX.MDP3", ReplayNativeFuturesApplicationFixture.Date,
            native.Clock.Identity.RunId, native.Clock.WorkerGenerationId, 7);
        Assert.Equal($"GLBX.MDP3|{admission.WorkerInstanceId:N}|{admission.GenerationId:N}|7", application.GetFuturesMarketHealth("ES20261218").Generation);
        var routes = Substitute.For<ICompositionRoutePlanStore>();
        var inputs = new WorkflowCompositionInputCache(market, routes, admissions, native.Clock);
        await inputs.PrepareAsync(view.SelectionBinding!, default); routes.ClearReceivedCalls();
        if (scenario == "stale") native.Clock.AdvanceClockTo(ReplayNativeFuturesApplicationFixture.Start.AddSeconds(2));
        if (scenario == "closed") await ownerAdmission.DisposeAsync();
        if (scenario == "foreign-generation") admissions.Admit(admission with { GenerationId = Guid.NewGuid() });
        var quotedAt = ReplayNativeFuturesApplicationFixture.Start;
        var context = Substitute.For<IIntrinsicTimeStrategyWorkflowRealtimeContext>();
        context.TimeProvider.Returns(native.Clock); context.CompositionInputs.Returns(inputs);
        var dates = Substitute.For<IValueDateProvider>(); dates.ValueDate.Returns(admission.ValueDate); context.ValueDateProvider.Returns(dates);
        var source = new WorkflowStrategyStateUpdatedEvent { Id = Guid.NewGuid(), State = view, EntityId = view.EntityId,
            WorkflowId = view.WorkflowId, WorkflowRevision = view.WorkflowRevision };
        await ExecuteOrderComposition.ExecuteAsync(source, context);
        var commands = context.ReceivedCalls().SelectMany(call => call.GetArguments()).ToArray();
        if (failure is not null)
        {
            var rejected = Assert.Single(commands.OfType<FailOrderCompositionCommand>());
            Assert.Equal(failure, rejected.Failure.ErrorMessage);
            Assert.Empty(commands.OfType<AcceptOrderCompositionPreparationCommand>());
        }
        else
        {
            var acceptance = Assert.Single(commands.OfType<AcceptOrderCompositionPreparationCommand>());
            var wire = MessagePackBinarySerializer.Shared.Deserialize<AcceptOrderCompositionPreparationCommand>(MessagePackBinarySerializer.Shared.Serialize(acceptance))!;
            var preparation = MessagePackBinarySerializer.Shared.Deserialize<CompositionPreparation>(wire.PreparedMarketPayload!.Value)!;
            CompositionPreparationService.Validate(preparation);
            Assert.Equal(CompositionPreparationAcceptance.Key(view), preparation.Key);
            var captured = Assert.Single(preparation.Snapshot.Instruments).Instrument;
            Assert.Equal("ES20261218", captured.FutureDefinition!.ContractId);
            Assert.Equal(50m, captured.FutureDefinition.Multiplier); Assert.Equal(.25m, captured.FutureDefinition.TickSize);
            Assert.Equal(quotedAt, captured.Quote.EventAtUtc); Assert.Equal(admission.GenerationId, captured.Quote.GenerationId);
            Assert.Empty(commands.OfType<FailOrderCompositionCommand>());
        }
        Assert.Empty(routes.ReceivedCalls());

        Assert.Equal(0, view.DecisionRuntimeVersion);
    }
    sealed class BoundHost(TimeProvider clock) : ReplayHostServicesBase, TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayClockBinding
    { public TimeProvider BusinessClock => clock; }
    sealed class NativeTheoryAttribute : TheoryAttribute
    {
        public NativeTheoryAttribute()
        { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IFM_TEST_NATIVE_REPLAY_LIBRARY"))) Skip = "Requires actual native replay book; source is explicitly synthetic."; }
    }
}
