using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed class OpeningAuthority:IBacktestingOpeningCapitalAuthority
 {
  ReplayOpeningCapitalAuthority? actual;
  public void Bind(ReplayOpeningCapitalAuthority value){if(Interlocked.CompareExchange(ref actual,value,null)is not null)throw new InvalidOperationException("Opening authority already bound.");}
  public Guid OpeningOperationId=>actual?.OpeningOperationId??Guid.Empty;
  public bool Allows(IFinancialRequest r,FinancialBookConfiguration b,LedgerPostingRequest p)=>actual?.Allows(r,b,p)==true;
  public bool AllowsQualification(ConfigureLedgerCommand r,FinancialBookConfiguration b,LedgerPostingCompletedEvent o)=>actual?.AllowsQualification(r,b,o)==true;
 }
 sealed class Allocation(BacktestingResidentRunContext run):IAsyncDisposable,IBacktestingResidentFinancialScope,IBacktestingResidentOwnedRunContext
 {
  public BacktestingResidentRunContext Run{get;}=run;public CancellationTokenSource Lifetime{get;}=new();
  public ReplayTimeProvider? Clock;public ReplayCausalBarrier? Barrier;public ReplayCausalWorkRegistry? Work;public ReplayBusinessScheduler? Scheduler;
  public BacktestingEmulatorClock? EmulatorClock;public BacktestingBrokerObservationContext? Observations;public EsDailyReplayExecutionBinding? Replay;
  public EsDailyRamSource? Ram;public BacktestingPreparedRamFinancialSourceOwner? Source;public BacktestingNormalFinancialGraph? Graph;
  public SeedExecutionPublicationScope? SeedPublication;
  public EsDailyTypedNormalFinancialComposition? Financial;public EsDailyDeploymentRequest? Request;
  public TomasAI.IFM.Framework.Messaging.NatsJetStream.NatsConnectionManager? Nats;
  public readonly OpeningAuthority Opening=new();public string? Directory,ResourceHash,PreparedHash,Failure;
  public ResidentApplication? Application;
  public TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel? QualifiedFutureDefinition;
  public ResidentReplayRunContext? Context;
  public BacktestingResidentFinancialRunState? ResidentState;
  public TomasAI.IFM.Framework.Storage.DbConnectionScope? Storage;
  public IDisposable? ServiceBinding,Monitor;
  public TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine.FileEmulatorLedgerStore? Store;
  public DeferredRunServices? RunServices;
  public bool Released;
  public int CleanupPhase;
  public ResidentAudit? Audit;
  public Dictionary<string,string?>? Configuration;
  BacktestingResidentFinancialView? lastView;
  public IDisposable? EnterRunContext()=>Application is null?null:Application.Runtime.Router.IsCurrent(Context!)?null:Application.Runtime.Router.EnterRun(Context!);
  public T Get<T>()where T:class=>(RunServices??Graph!.Services).GetService(typeof(T))as T??Graph!.Container.GetInstance<T>();
  public Guid RunId=>Run.RunId;public Guid SourceEpoch=>Run.SourceEpoch;
  readonly FinancialViewState financialView=new();
  public BacktestingResidentFinancialView? FinancialView
  {get{if(Released)return lastView;using var scope=EnterRunContext();return lastView=financialView.Read(this);}}
  public BacktestingResidentFinancialStatus FinancialStatus=>new(RunId,SourceEpoch,"Retained",Graph?.StartupAttempted==true,
   Financial?.ObservedFinancialClosure==true,Source?.ObservedDrained==true,false,Failure??"Normal startup allocation remains owned.",Source?.EvidencePath);
  public Task<BacktestingResidentRunResult> RunAsync(CancellationToken token)=>throw new InvalidOperationException("Startup recovery cannot replay strategy.");
  public Task CompleteAsync(CancellationToken token)=>throw new InvalidOperationException("BACKTEST.FINANCIAL.PARTIAL_STARTUP_REQUIRES_ORIGINAL_FINANCIAL_RECOVERY");
  public async ValueTask DisposeAsync()
  {
   if(Financial?.ObservedFinancialClosure!=true||Source?.ObservedDrained!=true)throw new InvalidOperationException("BACKTEST.FINANCIAL.UNJOINED_ALLOCATION_RETAINED");
   if(Application is not null){await Application.Owner.ReleaseResidentRunAsync(this).ConfigureAwait(false);return;}
   await Financial.StopFinancialCacheAsync(Lifetime.Token).ConfigureAwait(false);await Graph!.DisposeAsync().ConfigureAwait(false);
   if(Nats is not null)await Nats.DisposeAsync().ConfigureAwait(false);
   Scheduler!.Dispose();Observations!.Dispose();Lifetime.Cancel();Lifetime.Dispose();
  }
 }
 sealed class TimerLease(Allocation s,int registrations,int callbacks):IEsDailySnapshotFiniteTimerLease
 {
  public TimeProvider Clock=>s.Clock!;public TomasAI.IFM.Shared.EventModelActor.Contracts.IReplayBusinessScheduler Scheduler=>s.Scheduler!;
  public string ClockDomain=>s.Clock!.ClockDomainId;public int MaximumRegistrations=>registrations;public int MaximumCallbacksPerAdvance=>callbacks;
  public void RequireCurrent(){s.Lifetime.Token.ThrowIfCancellationRequested();s.Ram!.RequireHealthy();if(s.Clock!.ReplayFrameId is null||s.Source!.ObservedDrained)throw new InvalidOperationException("Actual material timer scope required.");}
  public void Dispose(){}
 }
}
