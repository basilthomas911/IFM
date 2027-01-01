using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Messaging;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using NATS.Client.Core;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 void Configure(WebApplicationBuilder builder,Container container,ILogger logger,Allocation s,BacktestingNormalFinancialSettings settings)
 {
  void Bind<T>(T value)where T:class{builder.Services.RemoveAll<T>();builder.Services.AddSingleton(value);container.RegisterInstance<T>(value);}
  Bind<IReplayBusinessScheduler>(s.Scheduler!);Bind(s.Replay!);
  Bind<IActorMessageOriginScope>(s.Work!);Bind<IActorMessageCompletionObserver>(s.Work!);
  Bind<IReplayCausalMessageTracker>(s.Work!);Bind<IReplayDurableEffectTracker>(s.Work!);Bind<IReplayDeferredWorkTracker>(s.Work!);
  Bind<IReplayClockBinding>(s.Work!); // Same work-registry business clock as the normal replay host.
  Bind(new TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy(0)); // Exact prepared-source clock, as qualified financial root.
  var actors=new BacktestingRamFinancialActorRegistry();Bind<IActorRegistry>(actors);
  Bind<IActorFactory>(new BacktestingRamFinancialActorFactory(container,actors));
  Bind<IBacktestingOpeningCapitalAuthority>(s.Opening);
  ConfigureAudit(builder);
  Bind<IParameterAccessPolicy>(new BacktestingRamMetadataAccessPolicy(new(s.Run.RunId,s.Run.Generation),
   s.Clock!,s.Barrier!,s.Lifetime.Token));
  s.Work!.RequireFrames();
  var username=builder.Configuration["Nats:Username"]??throw new InvalidDataException("Actual isolated NATS username required.");
  var password=builder.Configuration["Nats:Password"]??throw new InvalidDataException("Actual isolated NATS credential required.");
  s.Nats=new(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username=username,Password=password});
  Bind(s.Nats);
  var dedicatedUrl=builder.Configuration["IFM_TEST_NATS_URL"]??throw new InvalidDataException("Explicit isolated NATS URL required.");
  BacktestingNatsOptions.RequireDedicatedUrl(dedicatedUrl);
  var messaging=new BacktestingNatsOptions(s.Clock!.Identity,s.Clock,s.Nats,s.Work,dedicatedUrl){SubjectPrefix="ifm.backtest."+s.Run.RunId.ToString("N"),
   StreamName="ifm_backtest_"+s.Run.RunId.ToString("N"),DurableConsumerName="ifm_backtest_"+s.Run.RunId.ToString("N")};
  Bind<INatsProducerOptions>(messaging);Bind<INatsConsumerOptions>(messaging);
  Bind<INatsJetStreamProducerOptions>(messaging);Bind<INatsJetStreamConsumerOptions>(messaging);
  Bind<INatsEventListenerOptions>(new NatsEventListenerOptions{Url=dedicatedUrl});
  Bind<INatsJetStreamEventListenerOptions>(new NatsJetStreamEventListenerOptions{Url=dedicatedUrl,StreamName="ifm_backtest_events_"+s.Run.RunId.ToString("N"),DurableConsumerNamePrefix="ifm_backtest_"+s.Run.RunId.ToString("N")});
  var expected=new EsDailyPreparedDeploymentConfiguration(s.Run.RunId,s.Run.Generation,s.Clock!.WorkerGenerationId,
   s.ResourceHash!,s.PreparedHash!,s.PreparedHash!,input.Deployment.Guard with{ParameterSetId=s.Request!.GuardSetId,Version=s.Request.GuardVersion});
  s.Request=s.Request with{PreparedConfiguration=expected};
  var scope=new BacktestingPreparedDeploymentScope(s.Run,s.Clock,expected,
   new(s.Request with{PreparedConfiguration=null},expected.Guard,input.Deployment.StopRiskPolicy),()=>s.Lifetime.Token.ThrowIfCancellationRequested());
  scope.Install(builder.Services,container,builder.Configuration);
  if(seedReceipt is not null){
   s.SeedPublication=new(scope,s,input,seedReceipt);
   Bind<IEsDailyPreparedDeploymentScope>(s.SeedPublication);
  }
  BacktestingNormalFinancialInfrastructure.Configure(container,s.Clock,s.EmulatorClock!,s.Observations!,settings,logger,_=>{});
  BacktestingNormalFinancialInfrastructure.ConfigureCashAccounting(builder.Services,container,settings);
  // Backtesting deliberately does not take the Development plan-file registration branch.
  // Reuse the qualified financial root factory and its real lazy SI preparation dependency.
  builder.Services.RemoveAll<EsDailyPaperOwner>();
  builder.Services.AddSingleton(provider=>ActivatorUtilities.CreateInstance<EsDailyPaperOwner>(provider,
   container.GetInstance<ITradeBroker>(),
   new Func<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>(()=>
    container.GetInstance<TomasAI.IFM.Domain.Portfolio.GeneralLedger.Preparation.FinancialAuthorityPreparation>()),s.Replay!));
  builder.Services.RemoveAll<ITradeBroker>();builder.Services.AddSingleton(_=>container.GetInstance<ITradeBroker>());
  builder.Services.RemoveAll<EmulatorLedger>();builder.Services.AddSingleton(_=>container.GetInstance<EmulatorLedger>());
  builder.Services.RemoveAll<EmulatorScenario>();builder.Services.AddSingleton(_=>container.GetInstance<EmulatorScenario>());
  Bind(s.Observations!);Bind(new EsDailyConfiguredAccountScope(settings.Account));
 }
 async Task InitializeSourceAsync(Allocation s,BacktestingResidentRunContext run,CancellationToken token)
 {
  var paper=s.Get<EsDailyPaperOwner>();var broker=s.Get<ITradeBroker>();var ledger=s.Get<EmulatorLedger>();
  s.Source=new(run,new(s.Clock!,s.Barrier!,s.Work!,s.EmulatorClock!,ledger,input.Instrument,paper,broker,s.Observations!,s.Ram!,s.Replay!,s.Scheduler!,
   ()=>{paper.NotifyRamFinancialChange();s.Financial?.NotifyFinancialChanged();},
   async ct=>{if(s.Financial is{} financial)await financial.AwaitCurrentFinancialBoundaryAsync(ct).ConfigureAwait(false);}){IdleCoalescingBoundaryUtc=new DateTimeOffset(DateTime.SpecifyKind(s.Request.Activation.FlattenUtc,DateTimeKind.Utc))},
   input.SourceLimits with{EvidencePath=Path.Combine(s.Directory!,"source-join.json")},s.Lifetime.Token);
  using(s.Source.EnterCurrentFrame())
  {
   // Normal broker bridges own delivery; a fresh account checkpoint is startup work, not a price-row poll.
   var head=ledger.CommitBacktestingAccountRefresh(s.EmulatorClock!);s.Observations!.RequestAccountRefresh(head.Generation,head.SourceSequence);
  }
  await Task.CompletedTask;
 }
}

