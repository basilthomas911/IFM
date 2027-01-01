using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
namespace TomasAI.IFM.Application.Backtesting.Resident.Runner;
public sealed class BacktestingPreparedWorkflowRunnerFactory(EsDailyRuntimeImplementationCompatibility? compatibility=null):IBacktestingPreparedResidentRunnerFactory
{public IBacktestingResidentRunner Create(BacktestingPreparedResidentContext prepared)=>new BacktestingTypedPreparedWorkflowRunner(prepared,compatibility);}
/// <summary>Typed resident source composition over the existing native calculator, capture, serialized ingress and five C# policies.</summary>
public sealed class BacktestingPreparedWorkflowRunner:IBacktestingResidentRunner
{
 readonly BacktestingPreparedResidentContext prepared;
 internal static readonly EsDailyCanonicalLimits Limits=new(128,1024*1024,100000);
 public BacktestingPreparedWorkflowRunner(BacktestingPreparedResidentContext prepared)
 {
  var p=prepared.Payload;
  if(prepared.Definition is null||p.Classification is not(BacktestingPreparedSourceClassification.SyntheticControlled or BacktestingPreparedSourceClassification.IndependentHistoricalDerivation)||p.IndicatorPublications.IsDefault||!p.IndicatorPublications.IsEmpty||p.FaultInputs.IsDefault||!p.FaultInputs.IsEmpty||p.ReplayRecords.IsDefaultOrEmpty||p.InitialSeed.DcIndicators is not{Status:EsDailyFieldStatus.Present,Value:not null}||p.FeedPublications.IsDefault||p.FeedPublicationsSha256 is not{Length:64}||p.ReplayRecords.Any(x=>x.OriginalRowSha256 is not{Length:64})||p.StrategyTemplates.Any(x=>x.MarketTemplate is null||x.PolicyDeclarations is null))throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.EXPLICIT_PREPARATION_REQUIRED");
  if(p.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation&&p.ReplayRecords.Any(x=>!x.Provenance.AvailabilityModeled))throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.HISTORICAL_AVAILABILITY_MODEL_REQUIRED");
  // This bounded adapter has one saved completed cohort, not dynamic cohort publication support.
  // Fence unsupported source ranges at admission; never silently carry the seed into a later cohort.
  if(p.Classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation)
  {
   var nextCohortAvailable=checked(Long(p.InitialSeed.DcIndicators.Value.BarEndNs)+EsDailyCompletedCohortPolicy.IntervalNs+EsDailyCompletedCohortPolicy.BoundaryAllowanceNs);
   if(p.ReplayRecords.Any(x=>x.AvailableNs>=nextCohortAvailable))throw new BacktestingControlFailure(503,"BACKTEST.PREPARED.HISTORICAL_COHORT_ROLLOVER_UNSUPPORTED");
  }
  this.prepared=prepared;
 }
 public async Task<BacktestingResidentRunResult> RunAsync(BacktestingResidentRunContext run,CancellationToken token)
 {
  if(run.PreparedSessionId!=prepared.PreparedSessionId||run.ConfigurationRevision!=prepared.Revision||run.RunId==Guid.Empty||run.SourceEpoch==Guid.Empty||run.Results is null)throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_BINDING_MISMATCH");
  var p=prepared.Payload;var started=Stopwatch.GetTimestamp();var source=run.SourceEpoch;var scope="Resident/"+run.RunId.ToString("N");
  var clock=new ReplayTimeProvider(Utc(p.ReplayRecords[0].AvailableNs),new ReplayGeneration(run.RunId,run.Generation),128);
  var native=new HistoricalNativeSnapshotAdapter(new(run.RunId,p.SessionDate,p.Instruments.Single(x=>x.Root=="ES").Contract,"SavedTypedResident.v1"),new(){CaptureOnly=true,SourceEpoch=source,RthOpenUtc=Utc(p.Calendar.SessionOpenNs).UtcDateTime,FlattenUtc=Utc(Long(p.Calendar.FlattenNs!)).UtcDateTime,SourceResolution="RawTrades.v1"},Limits,32);
  var sink=new Sink();using var selection=new EsDailySnapshotSelectionCoordinator(TimeProvider.System,_=>TimeProvider.System.GetUtcNow()+TimeSpan.FromSeconds(5),Limits,128,256);
  var workflow=new EsDailySnapshotWorkflow(sink,PhysicalNs,Limits,"PhysicalUtc",new EsDailySnapshotMarketPolicy(),selection,new EsDailySnapshotCompositionPolicy(),new EsDailySnapshotRiskPolicy(Limits));
  var reader=new ResidentPreparedSourceView(prepared,native,run.Strategies);var ingress=new EsDailySnapshotIngress(reader,new Dispatcher(workflow),_=>Mapping(),Limits,256);
  var serial=new EsDailySerializedSnapshotIngress(ingress,new(1,8*1024*1024,TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(5)),TimeProvider.System,clock);
  await serial.StartAsync(token);int trades=0,itis=0,milestones=0,groups=0,snapshots=0,decisions=0;long last=0;double? firstMs=null;
  var business=new Dictionary<string,int>(StringComparer.Ordinal);var reason=new Dictionary<string,int>(StringComparer.Ordinal);var selectedStages=new List<object>();var cancelled=false;
  try
  {
   foreach(var row in p.ReplayRecords)
   {
    token.ThrowIfCancellationRequested();Advance(clock,Utc(row.AvailableNs));last=row.Ordinal;if(row.Kind!=BacktestingPreparedReplayKind.Trade)continue;trades++;
    var indicator=reader.DcIndicatorsAt(row.AvailableNs);var presence=new HistoricalIndicatorPresence(Present(indicator.Ema20),Present(indicator.Ema50),Present(indicator.Ema200),Present(indicator.Atr14));
    var nativeOrdinal=NativeOrdinal(p.Classification,row,trades);
    native.Observe(new(trades,row.EventNs,Decimal(row.TradePrice!),row.TradeQuantity!.Value,new(){Atr14=Number(indicator.Atr14),Ema20=Number(indicator.Ema20),Ema50=Number(indicator.Ema50),Ema200=Number(indicator.Ema200),BarEndNs=MaybeLong(indicator.BarEndNs),PublishedNs=MaybeLong(indicator.PublishedNs)}){OriginalSourceOrdinal=nativeOrdinal},new(row.Provenance.AvailabilityModel,"1",row.Provenance.SourceSha256,row.Provenance.SourceSha256,row.AvailableNs),presence);
    if(row.Ordinal<=p.InitialSeed.PrefixLastOrdinal)continue;
    var update=native.CurrentSourceUpdate;var milestone=EsDailyNativeMilestonePublication.Extract(update.Facts,update.OriginalPrefixComplete,update.BullSignal is not null||update.BearSignal is not null);
    async Task Capture(FuturesItiSignalV2ReadModel? signal,EsDailyNativeMilestoneObservation? price)
    {
     reader.Set(row,price);sink.Clear();var trigger=new EsDailySnapshotCaptureTrigger("ResidentPrepared",scope,Guid.NewGuid(),source.ToString("D"),nativeOrdinal,row.EventNs,row.AvailableNs,row.AvailableNs,row.AvailableNs,PublicationKind:price?.SourceKind??"Prepared.ExistingAsymmetricIti.v1",PublicationId:price?.TechnicalIdentity,PayloadSha256:row.OriginalRowSha256,TriggerFacts:EsDailyField<EsDailyTrigger>.Present(new(){Price=EsDailyField<EsDailyNumber>.Present(row.TradePrice!),Size=N(row.TradeQuantity!.Value,"contracts"),Mode=signal is null?new():Text(signal.IntrinsicTimeMode.ToString()),Trend=signal is null?new():Text(signal.IntrinsicTimeTrend.ToString())}),InstrumentFacts:reader.InstrumentAt(row),SignalCreatedNs:row.AvailableNs,OriginalCreatedOnNs:row.EventNs,GeneratedNs:row.AvailableNs,ClockDomain:"UTC");
     var receipt=await serial.ReceiveAsync(new(trigger,price is null?EsDailyDeliveryKind.CaseFeedCompletion:EsDailyDeliveryKind.CaseFeedPriceObservation),token);
     token.ThrowIfCancellationRequested();if(receipt.Disposition!="Queued")throw new InvalidOperationException("BACKTEST.RESIDENT.SOURCE_DISPATCH_FAILED");await serial.Dispatcher.WhenIdleAsync().WaitAsync(token);token.ThrowIfCancellationRequested();
     if(serial.LastDispatchReceipt?.Disposition!="Dispatched"||workflow.AuditFailureCount!=0)throw new InvalidOperationException("BACKTEST.RESIDENT.WORKFLOW_DISPATCH_FAILED");
     var ss=sink.Snapshots.ToImmutableArray();var dd=sink.Decisions.OrderBy(x=>x.Identity.StrategyCode).ThenBy(x=>x.Operator).ToImmutableArray();
     if(ss.Length!=4||dd.Length<4||dd.Length>20||ss.Any(s=>!EsDailyProcessedDecisionSequence.Valid(dd.Where(d=>d.Identity==s.Identity).ToArray(),workflowFailure:sink.Failures.GetValueOrDefault(s.Identity.SnapshotId))))throw new InvalidOperationException("BACKTEST.RESIDENT.PROCESSED_PREFIX_REQUIRED");
     run.Results.Publish(new(groups+1,ss,dd){DecisionSequenceVersion=EsDailyProcessedDecisionSequence.Version,WorkflowFailures=sink.Failures.ToImmutableDictionary()});groups++;snapshots+=ss.Length;decisions+=dd.Length;firstMs??=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
     foreach(var d in dd.Where(d=>run.Strategies.Contains(d.Identity.StrategyCode.ToString()))){var key=d.BusinessDecision?.ToString()??d.ExecutionStatus.ToString();business[key]=business.GetValueOrDefault(key)+1;reason[d.ReasonCode]=reason.GetValueOrDefault(d.ReasonCode)+1;if(groups==1)selectedStages.Add(new{Strategy=d.Identity.StrategyCode.ToString(),Operator=d.Operator.ToString(),BusinessDecision=d.BusinessDecision?.ToString(),d.ReasonCode,d.Explanation});}
    }
    if(update.BullSignal is not null){itis++;await Capture(update.BullSignal,null);}if(update.BearSignal is not null){itis++;await Capture(update.BearSignal,null);}if(milestone is{CoveredByActualIti:false}){milestones++;await Capture(null,milestone);}
   }
  }
  catch(OperationCanceledException)when(token.IsCancellationRequested){cancelled=true;}
  finally{using var join=new CancellationTokenSource(TimeSpan.FromSeconds(5));await serial.StopAsync(join.Token);}
  var outcome=business.GetValueOrDefault("Failed")>0?BacktestingResidentOutcome.Error:BacktestingResidentOutcome.Completed;
  var data=JsonSerializer.SerializeToElement(new{run.RunId,run.SourceEpoch,prepared.PreparedSessionId,prepared.ProfileId,prepared.Revision,prepared.SessionDate,Classification=p.Classification.ToString(),FinancialExecutionEnabled=false,SourceRows=p.ReplayRecords.Length,ProcessedSourceRows=last,TradeRows=trades,ItiTriggers=itis,PriceMilestoneTriggers=milestones,Groups=groups,Snapshots=snapshots,Decisions=decisions,RunToFirstDecisionMilliseconds=firstMs,ReplayMilliseconds=Stopwatch.GetElapsedTime(started).TotalMilliseconds,BusinessDecisionCounts=business,ReasonCounts=reason,FirstSelectedStrategyDecisions=selectedStages,ExecutionDisabled=true,InputUnavailableIsNoTrade=false});
  return new(outcome,cancelled?"Cancelled; bounded completed workflow groups retained.":"C# source-to-snapshot evaluation complete; financial execution disabled. See actual operator reasons.",data,cancelled);
 }
 sealed class Sink:IEsDailySnapshotDecisionSink
 {public readonly ConcurrentQueue<EsDailyStrategySnapshot> Snapshots=[];public readonly ConcurrentQueue<EsDailyOperatorResult> Decisions=[];public readonly ConcurrentDictionary<string,EsDailyWorkflowFailure> Failures=new();public void Clear(){Snapshots.Clear();Decisions.Clear();Failures.Clear();}public ValueTask RecordSnapshotAsync(EsDailyStrategySnapshot s,CancellationToken t){Snapshots.Enqueue(s);return ValueTask.CompletedTask;}public ValueTask RecordAsync(EsDailyStrategySnapshot s,EsDailyOperatorResult d,CancellationToken t){Decisions.Enqueue(d);return ValueTask.CompletedTask;}public ValueTask RecordWorkflowFailureAsync(EsDailyStrategySnapshot s,ImmutableArray<EsDailyOperatorResult> prefix,EsDailySnapshotObserverFailure failure,CancellationToken t){Failures[s.Identity.SnapshotId]=new(failure.Operator,failure.Boundary,failure.Category,failure.Explanation);return ValueTask.CompletedTask;}}
 sealed class Dispatcher(EsDailySnapshotWorkflow workflow):IEsDailySnapshotCommandDispatcher{public ValueTask DispatchAsync(EvaluateEsDailyStrategySnapshotCommand c,CancellationToken t)=>workflow.EvaluateAsync(c,t);}
 internal static bool Present(EsDailyField<EsDailyNumber> f)=>f.Status==EsDailyFieldStatus.Present&&f.Value is not null;
 internal static long NativeOrdinal(BacktestingPreparedSourceClassification classification,BacktestingPreparedReplayRecord row,int trades)=>classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation?row.OriginalSequence:trades;
 internal static double Number(EsDailyField<EsDailyNumber> f)=>!Present(f)?0:f.Value!.NumericType==EsDailyNumericType.Float64?BitConverter.UInt64BitsToDouble(ulong.Parse(f.Value.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)):double.Parse(f.Value.ExactText!,CultureInfo.InvariantCulture);
 internal static decimal Decimal(EsDailyNumber n)=>n.NumericType==EsDailyNumericType.Float64?(decimal)BitConverter.UInt64BitsToDouble(ulong.Parse(n.BitsHex!,NumberStyles.HexNumber,CultureInfo.InvariantCulture)):decimal.Parse(n.ExactText!,CultureInfo.InvariantCulture);
 internal static long Long(EsDailyField<EsDailyNumber> f)=>long.Parse(f.Value!.ExactText!,CultureInfo.InvariantCulture);
 internal static long MaybeLong(EsDailyField<EsDailyNumber> f)=>Present(f)?Long(f):0;
 internal static EsDailyField<EsDailyNumber> N(long n,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"ResidentPrepared.v1",ExactText:n.ToString(CultureInfo.InvariantCulture)));
 internal static EsDailyField<string> Text(string s)=>EsDailyField<string>.Present(s);
 internal static DateTimeOffset Utc(long ns)=>new(DateTime.UnixEpoch.AddTicks(ns/100));
 static long PhysicalNs()=>checked((DateTimeOffset.UtcNow.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static void Advance(ReplayTimeProvider clock,DateTimeOffset target){while(clock.NextTimerUtc is{} due&&due<=target){clock.AdvanceClockTo(due);clock.DispatchDueTimers(128);}clock.AdvanceClockTo(target);clock.DispatchDueTimers(128);}
 static EsDailyClockMapping Mapping()=>new("Identity","1","UTC","UTC","PhysicalUtc",N(0).Value!,N(0).Value!,N(1).Value!,N(1).Value!);
}


