using System.Diagnostics;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
/// <summary>Evidence writer only. Its lock serializes log lines, never strategy work or source/exit processing.</summary>
public sealed class ResearchEntryTimeline:IDisposable {
 readonly object gate=new();readonly StreamWriter writer;long ordinal;
 public ResearchEntryTimeline(string path)=>writer=new(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536));
 public void Record(string phase,EsDailySnapshotPreparedBatch? batch=null,long? sourceRow=null,object? detail=null){lock(gate){writer.WriteLine(JsonSerializer.Serialize(new{Sequence=++ordinal,PhysicalTimestamp=Stopwatch.GetTimestamp(),Phase=phase,SourceRow=sourceRow,SourceKey=batch?.FullSourceKey,Fingerprint=batch?.Fingerprint,Detail=detail}));writer.Flush();}}
 public void Dispose(){lock(gate)writer.Dispose();}
}
