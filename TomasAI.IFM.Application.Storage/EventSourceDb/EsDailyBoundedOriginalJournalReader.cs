using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Storage.EventSourceDb;
/// <summary>Opt-in original-only reader. SQL never sends state snapshots or oversized payloads to the client.</summary>
public sealed partial class EsDailyBoundedOriginalJournalReader:IEsDailyBoundedOriginalJournalReader
{
 readonly IDbContextFactory databases;readonly string[] frameTypes;public EsDailyJournalReadLimits Limits{get;}
 public EsDailyBoundedOriginalJournalReader(IDbContextFactory databases,EsDailyJournalReadLimits limits)
 {ArgumentNullException.ThrowIfNull(databases);limits.Validate();this.databases=databases;Limits=limits;frameTypes=EventTypeRegistry.Default.GetReadIdentities(typeof(EsDailyFramesObservedEvent)).Distinct(StringComparer.Ordinal).ToArray();if(frameTypes.Length is <1 or >16||frameTypes.Any(x=>x.Length>4096))throw new InvalidOperationException("Bounded frame type catalog unavailable.");}
 public async Task<long> HeadAsync(string stream,CancellationToken token)
 {
  RequireStream(stream);var rows=await databases.ActorEventSourceDb.Use("EsDailySourceBounded.Head.v1","SELECT currentversion FROM event_stream_id WHERE eventstream=$1;").SetParameters(new One(stream)).ExecuteQueryAsync(r=>r.GetLong(0),token).ConfigureAwait(false);if(rows.Count>1)throw new InvalidDataException("Source stream identity conflict.");return rows.FirstOrDefault();
 }
 public async Task<EsDailyBoundedSourcePage> ReadAsync(string stream,long after,long through,CancellationToken token)
 {
  RequireStream(stream);if(after<0||through<after||through-after>Limits.MaximumRowsPerPage)throw new ArgumentOutOfRangeException(nameof(through));
  var rows=await databases.ActorEventSourceDb.Use("EsDailySourceBounded.OriginalWindow.v1",Sql).SetParameters(new Args(stream,after,through,Limits.MaximumRowsPerPage,Limits.MaximumEventBytes,Limits.MaximumPagePayloadBytes,frameTypes)).ExecuteQueryAsync(r=>new Row(r.GetLong(0),r.IsNull(1)?null:new(r.GetLong(1),r.GetLong(2),r.GetBool(3),r.IsNull(4)?null:r.GetBytes(4),r.GetLong(5),r.GetBool(6))),token).ConfigureAwait(false);
  if(rows.Count>Limits.MaximumRowsPerPage+1)throw new InvalidDataException("Bounded source SQL row limit violated.");return new(rows.FirstOrDefault()?.Head??0,rows.Where(r=>r.Value is not null).Select(r=>r.Value!).ToArray());
 }
 static void RequireStream(string stream){if(string.IsNullOrWhiteSpace(stream)||stream.Length>2048)throw new ArgumentException("Exact source stream required.");}
 sealed record Row(long Head,EsDailyBoundedSourceRow? Value);
 readonly record struct One(string Stream):IBindValue{public object Bind()=>BindValues.Values(Stream);}
 readonly record struct Args(string Stream,long After,long Through,int Rows,int EventBytes,int PageBytes,string[] FrameTypes):IBindValue{public object Bind()=>BindValues.Values(Stream,After,Through,Rows,EventBytes,PageBytes,FrameTypes);}
}
