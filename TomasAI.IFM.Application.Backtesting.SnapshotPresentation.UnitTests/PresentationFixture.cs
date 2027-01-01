using System.Data;
using System.Data.Common;
using System.Text.Json;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests;
public sealed class PresentationFixture
{
 public static readonly JsonSerializerOptions Json=EsDailyPresentationContract.Json();
 public readonly List<(EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult[] Results,EsDailyStrategyEvaluationFinalized Final)> Records=[];
 public readonly ReadTransaction Transaction;
 public readonly EsDailyPresentationScope Scope;
 public readonly EsDailyPresentationReader Reader;
 public readonly Dictionary<string,string> ResultHashes=[];
 public PresentationFixture(IEnumerable<(EsDailyStrategySnapshot Snapshot,EsDailyOperatorResult[] Results,EsDailyStrategyEvaluationFinalized Final)> supplied)
 {
  Records.AddRange(supplied);
  foreach(var result in Records.SelectMany(r=>r.Results))ResultHashes.Add(result.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),new(128,1_048_576,100000)));
  Transaction=new(this);Scope=new(Records[0].Snapshot.Identity.Namespace,Records[0].Snapshot.Identity.EvaluationScopeId);Reader=new(new NeverWrite(),Scope);
 }
 public PresentationFixture()
 {
  var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"actual-evaluations.json"));
  if(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))!="fea9344a1cb3a08d0992893dab3b12d41939d1e0964fb687aef32ae3334bd71a")throw new InvalidDataException("Genuine retained fixture pin conflict.");
  using var doc=JsonDocument.Parse(bytes);
  foreach(var item in doc.RootElement.EnumerateArray())Records.Add((item.GetProperty("snapshot").Deserialize<EsDailyStrategySnapshot>(Json)!,item.GetProperty("operators").Deserialize<EsDailyOperatorResult[]>(Json)!,item.GetProperty("finalization").Deserialize<EsDailyStrategyEvaluationFinalized>(Json)!));
  foreach(var result in Records.SelectMany(r=>r.Results))ResultHashes.Add(result.DecisionId,EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),new(128,1_048_576,100000)));
  Transaction=new(this);Scope=new(Records[0].Snapshot.Identity.Namespace,Records[0].Snapshot.Identity.EvaluationScopeId);Reader=new(new NeverWrite(),Scope);
 }
 public GetEsDailyPresentationQuery Query(EsDailyPresentationKind kind=EsDailyPresentationKind.Session)=>new(){Kind=kind,Namespace=Scope.Namespace,EvaluationScopeId=Scope.EvaluationScopeId,Contract=Records[0].Snapshot.InstrumentSession.Value!.Contract.Value!,ValueDate=DateOnly.ParseExact(Records[0].Snapshot.InstrumentSession.Value!.ValueDate.Value!,"yyyy-MM-dd"),Limit=20,
  OriginalTriggerId=Records[0].Snapshot.Identity.OriginalTriggerId,EvaluationId=Records.Single(r=>r.Snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).Snapshot.Identity.EvaluationId};
 public sealed class NeverWrite:IPostgresEventTransaction
 {
  public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default)=>throw new InvalidOperationException("Write transaction prohibited.");
  public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default)=>throw new InvalidOperationException("Write transaction prohibited.");
  public int ReadOnlyCalls;
  public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> f,CancellationToken t=default){ReadOnlyCalls++;throw new NotSupportedException("Controlled transaction facade; use actual enlisted readonly fixture for row tests.");}
 }
 public sealed class ReadTransaction(PresentationFixture fixture):IEnlistedPostgresTransaction
 {
  public readonly List<(string Sql,object?[] Parameters,PostgresQueryTimeout? Timeout)> Calls=[];
  public bool Stall;public bool AdvertiseOversized;public bool CorruptCanonical;
  public Task<int> ExecuteAsync(string s,object?[] p,CancellationToken t,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("Every mutation is prohibited.");
  public Task<object?> ScalarAsync(string s,object?[] p,CancellationToken t,PostgresQueryTimeout? timeout=null)=>throw new InvalidOperationException("No scalar operation is declared.");
  public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql,object?[] p,Func<DbDataReader,T> map,CancellationToken token,PostgresQueryTimeout? timeout=null)
  {
   token.ThrowIfCancellationRequested();Calls.Add((sql,p,timeout));if(Stall)await Task.Delay(Timeout.InfiniteTimeSpan,token);
   var table=new DataTable();
   if(sql.StartsWith("WITH parent",StringComparison.Ordinal))
   {
    for(var i=0;i<31;i++)table.Columns.Add("c"+i,i is 18?typeof(bool):i is 21 or 22?typeof(int):typeof(string));
    foreach(var record in fixture.Records.Where(r=>string.IsNullOrEmpty((string)p[4]!)||StringComparer.Ordinal.Compare(r.Snapshot.Identity.EvaluationId,(string)p[4]!)<0).OrderByDescending(r=>r.Snapshot.Identity.EvaluationId,StringComparer.Ordinal).Take((int)p[7]!))
    {
     var s=record.Snapshot;var cut=s.ObservationCut.Value!;
     foreach(var r in record.Results)table.Rows.Add(s.Identity.EvaluationId,s.Identity.SnapshotId,s.SnapshotHash,s.Identity.GroupId,s.Identity.StrategyCode.ToString(),s.Identity.OriginalTriggerId.ToString("D"),s.Identity.Horizon,s.InstrumentSession.Value!.Contract.Value,s.InstrumentSession.Value.ValueDate.Value,
      s.Trigger.Value!.Mode.Value??(object)DBNull.Value,s.Trigger.Value.Trend.Value??(object)DBNull.Value,JsonSerializer.Serialize(s.Trigger.Value.Price.Value,Json),cut.SignalCreatedNs.Value!.ExactText,cut.SignalCreatedNs.Status.ToString(),cut.SignalCreatedNs.Value.Unit,cut.SignalCreatedNs.Value.NumericType.ToString(),cut.ClockDomain.Value,record.Final.Aggregate.RecordingState,true,record.Final.Aggregate.FinancialEffect,record.Final.Aggregate.HandoffDisposition,record.Final.FinancialReceipts.Length,(int)r.Operator,r.Operator.ToString(),r.DecisionId,fixture.ResultHashes[r.DecisionId],r.ExecutionStatus.ToString(),r.BusinessDecision?.ToString(),r.ReasonCode,r.Explanation,record.Final.WorkflowFailure is null?DBNull.Value:JsonSerializer.Serialize(record.Final.WorkflowFailure,Json));
    }
   }
   else if(sql.StartsWith("SELECT signal_created_sort_ns",StringComparison.Ordinal))
   {
    table.Columns.Add("sort",typeof(string));var record=fixture.Records.SingleOrDefault(r=>r.Snapshot.Identity.EvaluationId==(string)p[4]!);
    if(record.Snapshot is not null)table.Rows.Add(record.Snapshot.ObservationCut.Value!.SignalCreatedNs.Value!.ExactText);
   }
   else if(sql.Contains("snapshot_data::text",StringComparison.Ordinal))
   {
    for(var i=0;i<7;i++)table.Columns.Add("c"+i,i is 5 or 6?typeof(int):typeof(string));
    var record=fixture.Records.Single(r=>r.Snapshot.Identity.EvaluationId==(string)p[5]!);var snapshot=JsonSerializer.Serialize(record.Snapshot,Json);var final=JsonSerializer.Serialize(record.Final,Json);
    table.Rows.Add(record.Snapshot.Identity.EvaluationId,record.Snapshot.SnapshotHash,snapshot,record.Final.Aggregate.RecordingState,final,AdvertiseOversized?1_048_577:System.Text.Encoding.UTF8.GetByteCount(snapshot),System.Text.Encoding.UTF8.GetByteCount(final));
   }
   else
   {
    table.Columns.Add("ordinal",typeof(int));table.Columns.Add("hash",typeof(string));table.Columns.Add("json",typeof(string));table.Columns.Add("bytes",typeof(byte[]));table.Columns.Add("jsonLength",typeof(int));table.Columns.Add("canonicalLength",typeof(int));
    foreach(var r in fixture.Records.Single(r=>r.Snapshot.Identity.EvaluationId==(string)p[0]!).Results){var json=JsonSerializer.Serialize(r,Json);var canonical=EsDailyCanonical.Encode(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,Json)),new(128,1_048_576,100000));table.Rows.Add((int)r.Operator,ResultHash(r),json,CorruptCanonical?new byte[]{1,2,3}:canonical,System.Text.Encoding.UTF8.GetByteCount(json),canonical.Length);}
   }
   var result=new List<T>();using var reader=table.CreateDataReader();while(reader.Read())result.Add(map(reader));return result;
  }
  static string ResultHash(EsDailyOperatorResult result)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(result,Json)),new(128,1_048_576,100000));
 }
}
