using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.ParameterSets.EsDaily;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

namespace TomasAI.IFM.Domain.Trade.IntegratedTests.Strategy.Workflow.IntrinsicTime;

public sealed partial class TradeSelectionRuntimeTests
{
    [Fact]
    public async Task EsDaily_six_month_history_publishes_assigns_and_activates_through_the_committed_deployment_saga()
        => await RunEsDailyDeploymentAsync(false);

    [Fact]
    public async Task EsDaily_recorded_history_deployment_publishes_assigns_and_activates_exact_versions()
        => await RunEsDailyDeploymentAsync(true);

    [Fact]
    public async Task EsDaily_initial_deployment_publishes_all_three_real_execution_graphs_before_activation()
        => await RunEsDailyDeploymentAsync(true,publishExecutionCatalog:true);

    [Theory]
    [InlineData(EsDailyDeploymentPhase.Requested)]
    [InlineData(EsDailyDeploymentPhase.GuardCalculated)]
    [InlineData(EsDailyDeploymentPhase.ChildrenPublished)]
    [InlineData(EsDailyDeploymentPhase.PortfolioPublished)]
    [InlineData(EsDailyDeploymentPhase.Assigned)]
    public async Task EsDaily_deployment_resumes_after_bounded_failure_without_republishing_children(EsDailyDeploymentPhase phase)
        => await RunEsDailyDeploymentAsync(true, resumeAfterFailure: true, faultPhase: phase, loseEffectReply: true);

    sealed class DeploymentFault
    {
        public bool Block = true; public int Attempts;
        public EsDailyDeploymentPhase Phase = EsDailyDeploymentPhase.ChildrenPublished;
        public bool LoseEffectReply;
    }
    sealed class FaultedDeploymentEffects(IEsDailyDeploymentEffects inner, DeploymentFault fault) : IEsDailyDeploymentEffects
    {
        public Task<bool> VerifyAsync(EsDailyDeploymentDefinition current, EsDailyDeploymentReceipt receipt, CancellationToken token)
            => inner.VerifyAsync(current, receipt, token);
        public async Task<EsDailyDeploymentReceipt> StepAsync(EsDailyDeploymentDefinition current, CancellationToken token)
        {
            if (current.Receipt.Phase == fault.Phase && Volatile.Read(ref fault.Block))
            {
                if (fault.LoseEffectReply) await inner.StepAsync(current, token);
                Interlocked.Increment(ref fault.Attempts);
                throw new IOException("Controlled isolated deployment failure at " + fault.Phase + "; effect reply lost=" + fault.LoseEffectReply);
            }
            return await inner.StepAsync(current, token);
        }
    }

    async Task RunEsDailyDeploymentAsync(bool recordedPrerequisites, bool resumeAfterFailure = false,
        EsDailyDeploymentPhase faultPhase = EsDailyDeploymentPhase.ChildrenPublished, bool loseEffectReply = false, bool publishExecutionCatalog = false)
    {
        var fault = new DeploymentFault { Phase = faultPhase, LoseEffectReply = loseEffectReply };
        await using var broker = new TomasAI.IFM.IntegrationTesting.IsolatedIntegrationInfrastructure("esdailydeploy", includeCql: false);
        await broker.StartBrokerOnlyAsync();
        await using var factory = Host(services =>
        {
            // Explicit authoring rights in this isolated Development fixture, using
            // the production access policy. Global parameter startup stays disabled.
            var access = new TomasAI.IFM.Domain.Reference.ParameterSets.Model.SingleUserDevelopmentParameterAccessPolicy("Development", true);
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.RemoveAll<IParameterAccessPolicy>(services);
            services.AddSingleton<IParameterAccessPolicy>(access);
            var container = (SimpleInjector.Container)services.Single(value => value.ServiceType == typeof(SimpleInjector.Container)).ImplementationInstance!;
            container.RegisterInstance<IParameterAccessPolicy>(access);
            if (resumeAfterFailure)
            {
                // This owner is cross-wired from Microsoft DI. Decorate that
                // registration so the command context observes the injected fault.
                Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.RemoveAll<IEsDailyDeploymentEffects>(services);
                services.AddSingleton<IEsDailyDeploymentEffects>(provider => new FaultedDeploymentEffects(
                    Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyDeploymentEffects>(provider), fault));
            }
        }, brokerUrl: broker.NatsUrl, actualMarketData: true);
        _ = factory.CreateClient();
        await IsolatedApplicationStartup.StartAsync(factory.Services);
        using var timeout = new CancellationTokenSource(recordedPrerequisites ? TimeSpan.FromMinutes(3) : TimeSpan.FromMinutes(20));
        var token = timeout.Token;
        var services = factory.Services;
        if (resumeAfterFailure) Assert.IsType<FaultedDeploymentEffects>(services.GetRequiredService<IContainerInstance>().Resolve<IEsDailyDeploymentEffects>());
        var actors = services.GetRequiredService<IActorService>();
        var store = services.GetRequiredService<EsDailySourceReadStore>();
        var calendar = services.GetRequiredService<IMarketSessionCalendar>();
        var parameters = services.GetRequiredService<IParameterSetsApi>();
        var contract = recordedPrerequisites ? "ES20261218" : "ES20270917";
        var added = await services.GetRequiredService<IMarketDataCommandApi>().AddFuturesContractAsync(new FuturesContractV3ReadModel
        {
            ContractId = contract, Symbol = "ES", Description = "Isolated deployment fixture", LocalSymbol = recordedPrerequisites ? "ESZ6" : "ESU7",
            SecurityType = "FUT", Currency = "USD", Exchange = "CME", Multiplier = "50", LastTradeDate = recordedPrerequisites ? new(2026, 12, 18) : new(2027, 9, 17)
        }, true).WaitAsync(token);
        Assert.True(added.Success, added.ErrorMessage);
        if(publishExecutionCatalog)
        {
            var definitions=services.GetRequiredService<IContainerInstance>().Resolve<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>();
            var snapshot=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
            var raw=System.Text.Json.JsonSerializer.Serialize(new { hd=new { publisher_id=1,instrument_id=123456,rtype=19,ts_event="1796653800000000000" },
                ts_recv="1796653800000000000",raw_symbol="ESZ6",asset="ES",instrument_class="F",underlying_id=0,currency="USD",exchange="CME",security_update_action="A",
                expiration="1797604200000000000",activation="1700000000000000000",contract_multiplier="50",min_price_increment="250000000" });
            var exact=TomasAI.IFM.Shared.MarketData.Definitions.ExactInstrumentDefinition.Parse("GLBX.MDP3",raw);
            await definitions.InsertAsync(snapshot,0,exact,token);
            await definitions.IndexSelectionAsync(new() { SnapshotId=snapshot,Dataset="GLBX.MDP3",PublisherId=1,InstrumentId=123456,
                RawSymbol="ESZ6",Root="ES",InstrumentClass="F",Currency="USD",Exchange="CME",Multiplier=50,TickSize=.25m,DefinitionTimestampUtc=now,
                DefinitionDigest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw))),
                RawDefinitionReference="Synthetic isolated execution catalog regression" },token);
            var completion = await NextSyntheticInstrumentCatalogCompletionAsync(definitions, now, token);
            await definitions.PublishAsync(new(snapshot,completion.UtcDateTime,1,["GLBX.MDP3"]),
                [new(TomasAI.IFM.Domain.Reference.Shared.ViewModels.TradeStrategyFamilyType.Futures,"ES","USD","XCME")],token);
        }
        var scope = Guid.NewGuid();
        var parameterPreflight = await parameters.StateAsync(scope, token);
        Assert.True(parameterPreflight.Success, parameterPreflight.ErrorMessage);
        Assert.Empty(parameterPreflight.Value!.Versions);
        var target = new EsDailySessionEntityId(scope, new(2026, 12, 1), contract, "RawWithInitialBarCalibration.v1");
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DateTime Open(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(9, 30)), eastern);
        DateTime Cutoff(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(
            TimeZoneInfo.ConvertTime(calendar.GetSession(day).EndUtc, eastern).TimeOfDay < new TimeSpan(16, 0, 0)
                ? new TimeOnly(12, 45) : new TimeOnly(15, 55)), eastern);
        static long Ns(DateTime at) => (at.Ticks - DateTime.UnixEpoch.Ticks) * 100;
        var roster = new List<DateOnly>();
        EsDailyHistorySourceSnapshot? history = null;
        if (recordedPrerequisites)
        {
            roster.AddRange(await SeedEsDailyRecordedHistoryAsync(services, target, token));
            history = await store.HistorySnapshotAsync(target.HistoryId, token);
        }
        if (!recordedPrerequisites) for (var day = new DateOnly(2026, 6, 1); day < target.Date; day = day.AddDays(1))
        {
            if (!calendar.IsTradingDate(day)) continue;
            roster.Add(day);
            var (indicators, _) = await SeedEsDailyIndicatorsAsync(services, day, contract, token);
            var id = target with { Date = day };
            var epoch = Guid.NewGuid();
            var activate = new ActivateEsDailySessionCommand
            {
                CommandId = Guid.NewGuid(), EntityId = id,
                Subject = new(ActorType.Command, ActivateEsDailySessionCommand.Actor, ActivateEsDailySessionCommand.Verb, id.Format()),
                Activation = new() { CaptureOnly = true, SourceEpoch = epoch, RthOpenUtc = Open(day), FlattenUtc = Cutoff(day),
                    History = history?.Definition ?? new(id.HistoryId, 0, [], []), HistorySnapshotEventLogId = history?.EventLogId ?? 0,
                    HistorySnapshotStreamVersion = history?.StreamVersion ?? 0,
                    PriorEligibleSessions = roster.SkipLast(1).TakeLast(5).ToArray(), CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
            };
            var active = await actors.RequestAsync<ActivateEsDailySessionCommand, EsDailySessionEntityId>(activate, token);
            Assert.True(active.Success, $"{day}: {active.ErrorMessage}");
            var open = Open(day);
            var observe = new ObserveEsDailyFramesCommand
            {
                CommandId = Guid.NewGuid(), EntityId = id, SourceEpoch = epoch, ExpectedRevision = 1,
                Subject = new(ActorType.Command, ObserveEsDailyFramesCommand.Actor, ObserveEsDailyFramesCommand.Verb, id.Format()),
                Frames = [new(1, Ns(open), 6000, 10, indicators), new(2, Ns(open.AddMinutes(1)), 5985, 10, indicators),
                    new(3, Ns(open.AddMinutes(2)), 6000, 10, indicators), new(4, Ns(open.AddMinutes(3)), 6001.5m, 10, indicators),
                    new(5, Ns(Cutoff(day)), 6010.25m, 10, indicators)]
            };
            var observed = await actors.RequestAsync<ObserveEsDailyFramesCommand, EsDailySessionEntityId>(observe, token);
            Assert.True(observed.Success, $"{day}: {observed.ErrorMessage}");
            do
            {
                history = await store.HistorySnapshotAsync(id.HistoryId, token);
                if (history?.Definition.Sessions.Any(session => session.Date == day) == true) break;
                await Task.Delay(20, token);
            } while (true);
            if (roster.Count % 20 == 0) output.WriteLine($"Committed {roster.Count} session histories through {day:yyyy-MM-dd}.");
        }
        Assert.True(roster.Count > 100);
        Assert.Equal(roster.Count, history!.Definition.Sessions.Length);
        var deploymentId = new EsDailyDeploymentId(Guid.NewGuid());
        var command = new BeginEsDailyDeploymentCommand
        {
            CommandId = Guid.NewGuid(), EntityId = deploymentId,
            Subject = new(ActorType.Command, BeginEsDailyDeploymentCommand.Actor, BeginEsDailyDeploymentCommand.Verb, deploymentId.Format()),
            Request = new()
            {
                PublishExecutionCatalog = publishExecutionCatalog,
                SessionId = target,
                Portfolio = new() { ParameterSetId = scope, Version = 1, Enabled = true, PortfolioId = 7, FundId = 101, AccountAlias = $"Isolated-Deployment-{scope:N}" },
                Strategies = Enum.GetValues<EsDailyStrategyKind>().Select(kind => new EsDailyStrategyParameterSet
                { ParameterSetId = Guid.NewGuid(), Version = 1, Kind = kind,
                    EntryWindows = kind switch
                    {
                        EsDailyStrategyKind.MorningBull => [new(570, 660)],
                        EsDailyStrategyKind.AfternoonBullFade => [new(810, 900)],
                        _ => [new(810, 900), new(900, 945)]
                    },
                    Workflow = publishExecutionCatalog ? TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionCatalog.Workflow(kind)
                        : new(Guid.NewGuid(), 1, new('a', 64), new(TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.StrategyCatalogKind.Deployment, Guid.NewGuid(), 1)) }).ToArray(),
                Filter = new() { ParameterSetId = Guid.NewGuid(), Version = 1 }, GuardSetId = Guid.NewGuid(), GuardVersion = 1,
                GuardCalculation = new() { CommandId = Guid.NewGuid(), EntityId = target.HistoryId, ExpectedRevision = history.Definition.Revision,
                    ForecastMonth = target.Date, ExpectedSessions = roster.ToArray(),
                    Subject = new(ActorType.Command, CalculateEsDailyGuardCommand.Actor, CalculateEsDailyGuardCommand.Verb, target.HistoryId.Format()) },
                Activation = new() { SourceEpoch = Guid.NewGuid(), RthOpenUtc = Open(target.Date), FlattenUtc = Cutoff(target.Date),
                    CalendarVersion = "ES.Daily.ExchangeCalendar.v1" }
            }
        };
        var started = await actors.RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(command, token);
        Assert.True(started.Success, started.ErrorMessage);
        var deployments = services.GetRequiredService<EsDailyDeploymentStore>();
        if (resumeAfterFailure)
        {
            while (Volatile.Read(ref fault.Attempts) < 3) await Task.Delay(50, token);
            var projector=services.GetRequiredService<IContainerInstance>().Resolve<TomasAI.IFM.Application.EventProjector.Contracts.IEventProjector<EsDailyDeploymentCommandActor>>();
            while(true)
            {
                var failed=await projector.GetOperationalStatesAsync(TomasAI.IFM.Shared.EventProjector.EventProjectorOperationalStatus.Failed,cancellationToken:token);
                var blocked=await projector.GetOperationalStatesAsync(TomasAI.IFM.Shared.EventProjector.EventProjectorOperationalStatus.Blocked,cancellationToken:token);
                if(failed.Concat(blocked).Any(row=>row.Outcome==TomasAI.IFM.Shared.EventProjector.EventProjectorOutcomeType.Failed))break;
                await Task.Delay(50,token);
            }
            var interrupted = (await deployments.ReadAsync(deploymentId, token))!;
            Assert.Equal(faultPhase, interrupted.Receipt.Phase);
            Assert.Equal(faultPhase >= EsDailyDeploymentPhase.ChildrenPublished ? 5 : 0, interrupted.Receipt.Children.Length);
            Volatile.Write(ref fault.Block, false);
            var resume = new ResumeEsDailyDeploymentCommand { CommandId = Guid.NewGuid(), EntityId = deploymentId, ExpectedRevision = interrupted.Revision,
                Subject = new(ActorType.Command, ResumeEsDailyDeploymentCommand.Actor, ResumeEsDailyDeploymentCommand.Verb, deploymentId.Format()) };
            var resumed = await actors.RequestAsync<ResumeEsDailyDeploymentCommand, EsDailyDeploymentId>(resume, token);
            Assert.True(resumed.Success, resumed.ErrorMessage);
            Assert.True((await actors.RequestAsync<ResumeEsDailyDeploymentCommand, EsDailyDeploymentId>(resume, token)).Success);
            Assert.Equal(interrupted.Receipt.Children, (await deployments.ReadAsync(deploymentId, token))!.Receipt.Children);
        }
        EsDailyDeploymentDefinition? deployed;
        while ((deployed = await deployments.ReadAsync(deploymentId, token))?.Receipt.Phase != EsDailyDeploymentPhase.Activated)
            await Task.Delay(50, token);
        Assert.Equal(resumeAfterFailure ? 7 : 6, deployed.Revision);
        Assert.Equal(5, deployed.Receipt.Children.Length);
        Assert.Single((await store.HistoryAsync(target.HistoryId, token))!.Calibrations);
        foreach (var child in deployed.Receipt.Children)
        {
            var published = await parameters.StateAsync(child.SetId, token);
            Assert.True(published.Success, published.ErrorMessage);
            Assert.Single(published.Value!.Versions);
        }
        Assert.True(deployed.Receipt.Guard!.CalculationEventLogId > 0);
        var assigned = await parameters.AssignmentAsync(TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model.EsDailyParameterScopeModel.Create(
            command.Request.Portfolio.AccountAlias, 101, 7), token);
        Assert.True(assigned.Success, assigned.ErrorMessage);
        Assert.Equal(deployed.Receipt.Portfolio, assigned.Value!.Assignment!.Reference);
        Assert.Equal(MessagePack.MessagePackSerializer.Serialize(deployed.Receipt.Activation),
            MessagePack.MessagePackSerializer.Serialize((await store.SessionAsync(target, token))!.Activation));
        Assert.True((await actors.RequestAsync<BeginEsDailyDeploymentCommand, EsDailyDeploymentId>(command, token)).Success);
        Assert.Equal(deployed.Revision, (await deployments.ReadAsync(deploymentId, token))!.Revision);
        Assert.Empty((await store.SessionAsync(target, token))!.Decisions);
        await global::SupervisorTestLifecycle.ShutdownAsync(services);
    }
}
