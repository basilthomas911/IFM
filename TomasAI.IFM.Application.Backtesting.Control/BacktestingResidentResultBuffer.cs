using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>One case's bounded immutable result references; no IO or shared mutable replay state.</summary>
internal sealed class BacktestingResidentResultBuffer(BacktestingResidentRunContext run,Action accepted):IBacktestingRuntimeResultSink
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 readonly object gate=new();readonly List<BacktestingResidentResultBatch> batches=[];long bytes;bool closed;
 readonly List<BacktestingResidentRuntimeBatch> runtimeBatches=[];long runtimeBytes;
 public bool HasRuntime{get{lock(gate)return runtimeBatches.Count!=0;}}
 public long Bytes{get{lock(gate)return bytes;}}
 public void PublishRuntime(BacktestingResidentRuntimeBatch batch)
 {
  lock(gate)
  {
   if(closed)throw new InvalidOperationException("BACKTEST.RESIDENT.RESULT_BUFFER_CLOSED");
   if(batches.Count!=0||batch.Sequence!=runtimeBatches.Count+1||batch.Result.SnapshotCount!=4||batch.Result.DecisionCount!=20)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_BATCH_INVALID");
   uint slots=0;
   foreach(var decision in batch.Result.Decisions)
   {
    var strategy=(int)decision.Snapshot.Strategy;var stage=(int)decision.Operator-1;
    if(!ReferenceEquals(decision.Snapshot.Group,batch.Result.Group)||strategy is<0 or>3||stage is<0 or>4)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_SLOT_INVALID");
    var bit=1u<<(strategy*5+stage);if((slots&bit)!=0)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_SLOT_DUPLICATE");slots|=bit;
   }
   if(slots!=0xfffff)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_SLOT_MISSING");
   var reservation=batch.Result.ReservedBytes;
   if(reservation<=0)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RESULT_RESERVATION_REQUIRED");
   if(reservation>run.MaximumRetainedResultBytes-runtimeBytes)throw new InvalidDataException("BACKTEST.RESIDENT.RUNTIME_RETAINED_MEMORY_LIMIT");
   runtimeBatches.Add(batch);runtimeBytes=checked(runtimeBytes+reservation);
  }
  accepted();
 }
 public BacktestingResidentRuntimeView? RuntimeView(long revision,bool partial)
 {lock(gate)return runtimeBatches.Count==0?null:new(run.RunId,run.Generation,revision,run.SourceEpoch,runtimeBytes,runtimeBatches.ToImmutableArray(),partial);}
 public void Publish(BacktestingResidentResultBatch batch)
 {
  lock(gate)
  {
   if(closed)throw new InvalidOperationException("BACKTEST.RESIDENT.RESULT_BUFFER_CLOSED");
   if(runtimeBatches.Count!=0)throw new InvalidDataException("BACKTEST.RESIDENT.MIXED_RESULT_MODES");
   if(batch.Sequence!=batches.Count+1||batch.Snapshots.IsDefaultOrEmpty||batch.Snapshots.Length>4||batch.Decisions.IsDefault||batch.Decisions.Length!=batch.Snapshots.Length*5)throw new InvalidDataException("BACKTEST.RESIDENT.RESULT_BATCH_INVALID");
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

