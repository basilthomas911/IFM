using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace TomasAI.IFM.Application.Backtesting.CaseScheduling;
public enum ReplayRootPhase { ReferenceConfigurationCalendar=0,Market=1,BrokerResponse=2,ScheduledWork=3 }
public sealed record ReplayRootKey(long AvailableAtUtcNs,ReplayRootPhase PhaseOrdinal,int DeclaredSourcePriority,long SourceSequence,string SourceId,long RecordOrdinal):IComparable<ReplayRootKey>
{
 public const string Contract="ReplayOrdering.v1";
 public void Validate(){if(AvailableAtUtcNs<=0||!Enum.IsDefined(PhaseOrdinal)||SourceSequence<0||RecordOrdinal<1||string.IsNullOrWhiteSpace(SourceId)||SourceId.Length>256||SourceId!=SourceId.Trim())throw new InvalidDataException("ORDER.ROOT_INVALID");}
 public int CompareTo(ReplayRootKey? b){if(b is null)return 1;int c=AvailableAtUtcNs.CompareTo(b.AvailableAtUtcNs);if(c!=0)return c;c=PhaseOrdinal.CompareTo(b.PhaseOrdinal);if(c!=0)return c;c=DeclaredSourcePriority.CompareTo(b.DeclaredSourcePriority);if(c!=0)return c;c=SourceSequence.CompareTo(b.SourceSequence);if(c!=0)return c;c=StringComparer.Ordinal.Compare(SourceId,b.SourceId);return c!=0?c:RecordOrdinal.CompareTo(b.RecordOrdinal);}
 public DateTimeOffset LogicalClockUtc=>DateTimeOffset.UnixEpoch.AddTicks(checked(AvailableAtUtcNs/100+(AvailableAtUtcNs%100==0?0:1)));
 public string RootId=>SourceId+"#"+RecordOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
public sealed record ReplaySourceOrdering(string SourceId,string Stage,ReplayRootPhase PhaseOrdinal,int DeclaredSourcePriority,string SequenceContract,string SourceSchemaSha256)
{
 public void Validate(){new ReplayRootKey(1,PhaseOrdinal,DeclaredSourcePriority,0,SourceId,1).Validate();if(Stage is not("Preparation" or "ReplayRoot")||SequenceContract is not("RecordedSourceSequence.v1" or "SchemaRecordOrdinalAsSequence.v1")||!ReplayOrderingProfile.IsHash(SourceSchemaSha256))throw new InvalidDataException("ORDER.SOURCE_CONTRACT_REQUIRED");}
 public ReplayRootKey Bind(long availableNs,long? sequence,long ordinal){Validate();if(Stage!="ReplayRoot")throw new InvalidDataException("ORDER.PREPARATION_IS_NOT_ROOT");var k=new ReplayRootKey(availableNs,PhaseOrdinal,DeclaredSourcePriority,SequenceContract=="SchemaRecordOrdinalAsSequence.v1"?ordinal:sequence??throw new InvalidDataException("ORDER.RECORDED_SEQUENCE_REQUIRED"),SourceId,ordinal);k.Validate();return k;}
}
public sealed record ReplayTimerOrdering(string Owner,string SourceId,ReplayRootPhase PhaseOrdinal,int DeclaredSourcePriority)
{ public string SequenceContract { get; init; }="LogicalTimerOccurrence.v1"; public bool Financial { get; init; } }
public sealed record ReplayOrderingProfile(int Version,string OrderingContract,string SourcesSha256,string TimerProfileSha256,ReplaySourceOrdering[] Sources,ReplayTimerOrdering[] Timers)
{
 public static bool IsHash(string? s)=>s is{Length:64}&&s.All(char.IsAsciiHexDigitLower);
 public void Validate(){if(Version!=1||OrderingContract!=ReplayRootKey.Contract||!IsHash(SourcesSha256)||!IsHash(TimerProfileSha256)||Sources is not{Length:>0 and <=256}||Timers is not{Length:>0 and <=128}||Sources.Select(s=>s.SourceId).Distinct(StringComparer.Ordinal).Count()!=Sources.Length||Timers.Select(s=>s.Owner).Distinct(StringComparer.Ordinal).Count()!=Timers.Length)throw new InvalidDataException("ORDER.PROFILE_INVALID");foreach(var s in Sources)s.Validate();foreach(var t in Timers){if(string.IsNullOrWhiteSpace(t.Owner)||t.Owner.Length>128||t.SequenceContract is not("LogicalTimerOccurrence.v1" or "CausalRegistrationOrdinal.v1")||t.PhaseOrdinal is not(ReplayRootPhase.BrokerResponse or ReplayRootPhase.ScheduledWork))throw new InvalidDataException("ORDER.TIMER_CONTRACT_INVALID");new ReplayRootKey(1,t.PhaseOrdinal,t.DeclaredSourcePriority,0,t.SourceId,1).Validate();}if(Sources.Select(s=>s.SourceId).Intersect(Timers.Select(t=>t.SourceId),StringComparer.Ordinal).Any()||Timers.Select(t=>t.SourceId).Distinct(StringComparer.Ordinal).Count()!=Timers.Length)throw new InvalidDataException("ORDER.SOURCE_ID_CONFLICT");}
 public static ReplayOrderingProfile Read(byte[] bytes,string sourcesSha,string timerSha){if(bytes.Length is <2 or >1048576)throw new InvalidDataException("ORDER.PROFILE_BOUND");using var d=JsonDocument.Parse(bytes);Duplicates(d.RootElement);var p=JsonSerializer.Deserialize<ReplayOrderingProfile>(bytes,new JsonSerializerOptions{RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("ORDER.PROFILE_REQUIRED");p.Validate();if(p.SourcesSha256!=sourcesSha||p.TimerProfileSha256!=timerSha)throw new InvalidDataException("ORDER.PROFILE_FOREIGN_INPUTS");return p;}
 static void Duplicates(JsonElement e){if(e.ValueKind==JsonValueKind.Object){var set=new HashSet<string>(StringComparer.Ordinal);foreach(var p in e.EnumerateObject()){if(!set.Add(p.Name))throw new InvalidDataException("ORDER.DUPLICATE_JSON");Duplicates(p.Value);}}else if(e.ValueKind==JsonValueKind.Array)foreach(var v in e.EnumerateArray())Duplicates(v);}
}
public sealed record ReplayOrderedRoot<T>(ReplayRootKey Key,T Payload);
public static class ReplayOrderedMerge
{
 public static async IAsyncEnumerable<ReplayOrderedRoot<T>> MergeAsync<T>(IReadOnlyDictionary<string,IAsyncEnumerable<ReplayOrderedRoot<T>>> sources,int maximumSources=128,[EnumeratorCancellation]CancellationToken token=default)
 {if(maximumSources<1||sources.Count>maximumSources)throw new InvalidOperationException("ORDER.SOURCE_CAPACITY");var all=new List<Cursor<T>>();var queue=new PriorityQueue<Cursor<T>,ReplayRootKey>();try{foreach(var (id,source) in sources.OrderBy(p=>p.Key,StringComparer.Ordinal)){var c=new Cursor<T>(id,source.GetAsyncEnumerator(token));all.Add(c);if(await c.Move())queue.Enqueue(c,c.Value.Key);}while(queue.TryDequeue(out var c,out _)){token.ThrowIfCancellationRequested();yield return c.Value;if(await c.Move())queue.Enqueue(c,c.Value.Key);}}finally{List<Exception>? errors=null;foreach(var c in all){try{await c.Iterator.DisposeAsync();}catch(Exception e){(errors??=[]).Add(e);}}if(errors is not null)throw new AggregateException("ORDER.SOURCE_CLOSE_FAILED",errors);}}
 sealed class Cursor<T>(string source,IAsyncEnumerator<ReplayOrderedRoot<T>> iterator){ReplayRootKey? prior;public IAsyncEnumerator<ReplayOrderedRoot<T>> Iterator=>iterator;public ReplayOrderedRoot<T> Value=>iterator.Current;public async ValueTask<bool> Move(){if(!await iterator.MoveNextAsync())return false;var k=Value.Key;k.Validate();if(k.SourceId!=source||prior is{} p&&(k.RecordOrdinal<=p.RecordOrdinal||k.SourceSequence<p.SourceSequence||k.CompareTo(p)<0))throw new InvalidDataException("ORDER.SOURCE_OR_DECLARATION_CONTRADICTION:"+source);prior=k;return true;}}
}
