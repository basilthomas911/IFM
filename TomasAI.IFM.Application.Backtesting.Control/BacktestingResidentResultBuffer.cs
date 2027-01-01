using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>One case's bounded immutable result references; no IO or shared mutable replay state.</summary>
internal sealed class BacktestingResidentResultBuffer(BacktestingResidentRunContext run,Action accepted):IBacktestingRuntimeResultSink
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 readonly object gate=new();readonly List<BacktestingResidentResultBatch> batches=[];long bytes;bool closed;
 readonly List<BacktestingResidentRuntimeBatch> runtimeBatches=[];long runtimeBytes;
 IBacktestingResidentSourceTrades? sourceTrades;
 public void BindSourceTrades(Guid runId,Guid sourceEpoch,IBacktestingResidentSourceTrades source)
 {ArgumentNullException.ThrowIfNull(source);lock(gate){if(closed||sourceTrades is not null||runId!=run.RunId||sourceEpoch!=run.SourceEpoch||source.RowCount<0||source.ConsumedRows!=0)throw new InvalidDataException("BACKTEST.RESIDENT.SOURCE_VIEW_SCOPE_INVALID");sourceTrades=source;}}
 public bool HasRuntime{get{lock(gate)return runtimeBatches.Count!=0||sourceTrades is not null;}}
 public long Bytes{get{lock(gate)return bytes;}}
 public void PublishRuntime(BacktestingResidentRuntimeBatch batch)
 {
  lock(gate)
  {
   if(closed)throw new InvalidOperationException("BACKTEST.RESIDENT.RESULT_BUFFER_CLOSED");
   var replace=batch.Sequence>=1&&batch.Sequence<=runtimeBatches.Count;
   BacktestingResidentRuntimeBatch? previous=replace?runtimeBatches[checked((int)batch.Sequence-1)]:null;
   if(previous is not null&&(previous.Result.FinancialHandoff?.Phase!="Pending"||batch.Result.FinancialHandoff is null||batch.Result.FinancialHandoff.Phase=="Pending"||!ReferenceEquals(previous.Result.Group,batch.Result.Group)||previous.Result.DeclaredBytes!=batch.Result.DeclaredBytes||previous.Result.DecisionCount!=batch.Result.DecisionCount||previous.Result.Decisions.Zip(batch.Result.Decisions).Any(pair=>!ReferenceEquals(pair.First,pair.Second))))throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_REPLACEMENT_INVALID");
   if(batch.Result.FinancialHandoff is{} h&&h.GroupId!=batch.Result.Group.GroupId)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_HANDOFF_SCOPE_INVALID");
   if(batch.Result.FinancialHandoff?.Phase=="Pending"&&(batch.Result.Decisions.IsEmpty||batch.Result.Decisions[^1].Operator!=EsDailyOperator.RiskManagement||batch.Result.Decisions[^1].BusinessDecision!=EsDailyBusinessDecision.RiskApproved))throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_PENDING_REQUIRES_RISK_APPROVAL");
   var routed=batch.Result.Group.Routing;var expected=routed is null?4:routed.IsSelected?1:0;
   if(batches.Count!=0||!replace&&batch.Sequence!=runtimeBatches.Count+1||batch.Result.SnapshotCount!=expected||batch.Result.DecisionCount<expected||batch.Result.DecisionCount>expected*5||routed?.Kind==EsDailyRouteKind.None)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_BATCH_INVALID");
   uint slots=0;var counts=new int[4];var continued=new[]{true,true,true,true};
   foreach(var decision in batch.Result.Decisions)
   {
    var strategy=(int)decision.Snapshot.Strategy;var stage=(int)decision.Operator-1;
    if(!ReferenceEquals(decision.Snapshot.Group,batch.Result.Group)||strategy is<0 or>3||stage is<0 or>4)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_SLOT_INVALID");
    var bit=1u<<(strategy*5+stage);if((slots&bit)!=0)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_SLOT_DUPLICATE");slots|=bit;
    if(stage!=counts[strategy]||!continued[strategy]||decision.BusinessDecision==EsDailyBusinessDecision.BlockedByUpstream||decision.ExecutionStatus is EsDailyExecutionStatus.Pending or EsDailyExecutionStatus.Running)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_PREFIX_INVALID");
    counts[strategy]++;continued[strategy]=EsDailyProcessedDecisionSequence.Continues(decision.Operator,decision.ExecutionStatus,decision.BusinessDecision);
   }
   if(batch.Result.Group.Snapshots.Any(h=>counts[(int)h.Strategy]==0||continued[(int)h.Strategy]))throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_TERMINAL_MISSING");
   var reservation=batch.Result.ReservedBytes;
   if(reservation<=0)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_RESERVATION_REQUIRED");
   var retainedBefore=runtimeBytes-(previous?.Result.ReservedBytes??0);
   if(reservation>run.MaximumRetainedResultBytes-retainedBefore)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RETAINED_MEMORY_LIMIT");
   if(replace)runtimeBatches[checked((int)batch.Sequence-1)]=batch;else runtimeBatches.Add(batch);runtimeBytes=checked(retainedBefore+reservation);
  }
  accepted();
 }
 public BacktestingResidentRuntimeView? RuntimeView(long revision,bool partial)
 {lock(gate){var consumed=sourceTrades?.ConsumedRows??0;if(consumed<0||consumed>(sourceTrades?.RowCount??0))throw new InvalidDataException("BACKTEST.RESIDENT.SOURCE_PROGRESS_INVALID");return runtimeBatches.Count==0&&sourceTrades is null?null:new(run.RunId,run.Generation,revision,run.SourceEpoch,runtimeBytes,runtimeBatches.ToImmutableArray(),partial){SourceProgress=sourceTrades is null?null:new(run.RunId,run.SourceEpoch,sourceTrades,consumed){ConsumedSignals=(sourceTrades as IBacktestingResidentSourceSignals)?.SignalCount??0}};}}
 public void Publish(BacktestingResidentResultBatch batch)
 {
  lock(gate)
  {
   if(closed)throw new InvalidOperationException("BACKTEST.RESIDENT.RESULT_BUFFER_CLOSED");
   if(runtimeBatches.Count!=0)throw new InvalidDataException("BACKTEST.RESIDENT.MIXED_RESULT_MODES");
   BacktestingResidentMultipartArchive.RequireBatch(batch,batches.Count+1);
   try{using var count=new ResultCountStream(run.MaximumResultBytes-bytes);JsonSerializer.Serialize(count,batch,Json);bytes=checked(bytes+count.Length);}
   catch(InvalidDataException e)when(e.Message=="BACKTEST.RESIDENT.RESULT_BYTE_LIMIT")
   {throw new BacktestingResidentPartialFailure(e.Message,new(BacktestingResidentOutcome.Error,"Result memory limit reached; only prior completed evaluations retained.",JsonSerializer.SerializeToElement(new{resultMemoryLimitReached=true,rejectedSequence=batch.Sequence,retainedBatches=batches.Count,retainedBytes=bytes}),true));}
   batches.Add(batch);
  }
  accepted();
 }
 public void Seal(){lock(gate)closed=true;}
 public BacktestingResidentResultView View(long revision,bool partial)
 {lock(gate)return new(run.RunId,run.Generation,revision,run.SourceEpoch,bytes,batches.ToImmutableArray(),partial);}
 sealed class ResultCountStream(long maximum):Stream
 {
  long length;public override void Write(byte[] b,int o,int n)=>Write(b.AsSpan(o,n));
  public override void Write(ReadOnlySpan<byte> b){if(b.Length>maximum-length)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_BYTE_LIMIT");length+=b.Length;}
  public override long Length=>length;public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Position{get=>length;set=>throw new NotSupportedException();}
  public override void Flush(){}public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
 }
}

