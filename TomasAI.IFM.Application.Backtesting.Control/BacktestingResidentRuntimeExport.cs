using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.Control;
/// <summary>Explicit UI detail/save boundary, never typed evaluation or result admission.</summary>
internal static class BacktestingResidentRuntimeExport
{
 static readonly ConditionalWeakTable<BacktestingResidentRuntimeBatch,Lazy<BacktestingResidentResultBatch>> exported=new();
 static readonly EsDailyCanonicalLimits limits=new(128,1048576,100000);
 internal static BacktestingResidentResultBatch Batch(BacktestingResidentRuntimeBatch batch)=>exported.GetValue(batch,b=>new(()=>
 {
  return UncachedBatch(b);
 },LazyThreadSafetyMode.ExecutionAndPublication)).Value;
 internal static BacktestingResidentResultView View(BacktestingResidentRuntimeView view)=>new(view.RunId,view.Generation,view.Revision,view.SourceEpoch,0,view.Batches.Select(Batch).ToImmutableArray(),view.IsPartial);
 internal static BacktestingResidentResultBatch UncachedBatch(BacktestingResidentRuntimeBatch batch)
 {if(batch.Result.Group.Routing is{IsSelected:false} route)return new(batch.Sequence,[],[]){DecisionSequenceVersion=EsDailyProcessedDecisionSequence.Version,Routing=TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation.Capture(batch.Result.Group.GroupId,batch.Result.Group.Trigger,route)};var wire=EsDailyRuntimeWireMaterializer.Materialize(batch.Result,limits,batch.PayloadMaterializer);return new(batch.Sequence,wire.Snapshots,wire.Decisions){FinancialHandoff=wire.FinancialHandoff,DecisionSequenceVersion=EsDailyProcessedDecisionSequence.Version,Routing=batch.Result.Group.Routing is{} selectedRoute?TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation.Capture(batch.Result.Group.GroupId,batch.Result.Group.Trigger,selectedRoute):null};}
 internal static BacktestingResidentResultView StreamingView(BacktestingResidentRuntimeView view)=>new(view.RunId,view.Generation,view.Revision,view.SourceEpoch,0,[],view.IsPartial);
 internal static JsonConverter<BacktestingResidentResultView> StreamingConverter(BacktestingResidentRuntimeView view,CancellationToken token)=>new StreamingViewConverter(view,token);
 sealed class StreamingViewConverter(BacktestingResidentRuntimeView view,CancellationToken token):JsonConverter<BacktestingResidentResultView>
 {
  public override BacktestingResidentResultView Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)=>throw new NotSupportedException();
  public override void Write(Utf8JsonWriter writer,BacktestingResidentResultView value,JsonSerializerOptions options)
  {
   string Name(string name)=>options.PropertyNamingPolicy?.ConvertName(name)??name;
   writer.WriteStartObject();writer.WriteString(Name(nameof(value.RunId)),value.RunId);writer.WriteNumber(Name(nameof(value.Generation)),value.Generation);writer.WriteNumber(Name(nameof(value.Revision)),value.Revision);writer.WriteString(Name(nameof(value.SourceEpoch)),value.SourceEpoch);writer.WriteNumber(Name(nameof(value.Bytes)),value.Bytes);
   writer.WriteStartArray(Name(nameof(value.Batches)));
   foreach(var batch in view.Batches)
   {
    token.ThrowIfCancellationRequested();
    // No cross-group cache: reject at the bounded destination before materializing the next group.
    JsonSerializer.Serialize(writer,UncachedBatch(batch),options);writer.Flush();
   }
   writer.WriteEndArray();writer.WriteBoolean(Name(nameof(value.IsPartial)),value.IsPartial);writer.WriteEndObject();
  }
 }
}
