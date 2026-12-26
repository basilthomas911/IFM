using System.Text.Json;
using MessagePack;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Presentation;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Presentation;
namespace TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests;
public sealed class NormalPresentationTests
{
 static T Body<T>(EsDailyPresentationEnvelope e)=>JsonSerializer.Deserialize<T>(e.BodyUtf8,PresentationFixture.Json)!;
 [Fact] public async Task Grid_reads_one_bounded_scalar_projection_with_all_five_real_stages()
 {
  var f=new PresentationFixture();var e=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(),default);var page=Body<EsDailyPresentationPage>(e);
  Assert.Equal(4,page.Evaluations.Length);Assert.False(page.HasMore);Assert.Single(f.Transaction.Calls);
  var sql=f.Transaction.Calls[0].Sql;
  Assert.DoesNotContain("snapshot_data",sql);Assert.DoesNotContain("result_data",sql);Assert.DoesNotContain("result_canonical",sql);
  Assert.Contains("LIMIT 105",sql);Assert.Contains("signal_created_sort_ns DESC NULLS LAST",sql);
  foreach(var row in page.Evaluations)
  {
   var actual=f.Records.Single(r=>r.Snapshot.Identity.EvaluationId==row.EvaluationId);
   Assert.Equal(actual.Snapshot.Identity.OriginalTriggerId.ToString("D"),row.OriginalTriggerId);
   Assert.Equal(actual.Snapshot.ObservationCut.Value!.SignalCreatedNs.Value!.ExactText,row.OriginalSignalTime.ExactNanoseconds);
   Assert.Equal(5,row.Operators.Length);Assert.All(row.Operators,s=>Assert.Equal("NotFetched",s.ChecksProjection));
   Assert.Equal("ProjectedColumns",row.Recording.IntegrityScope);Assert.Equal("NotObserved",row.Financial.ObservationState);
   foreach(var stage in row.Operators)Assert.Equal(actual.Results.Single(r=>(int)r.Operator==stage.Ordinal).ReasonCode,stage.ReasonCode);
  }
  Assert.True(e.BodyUtf8.Length<EsDailyPresentationContract.MaximumGridBytes);
  Assert.Equal(e,MessagePackSerializer.Deserialize<EsDailyPresentationEnvelope>(MessagePackSerializer.Serialize(e)) with{BodyUtf8=e.BodyUtf8});
 }
 [Fact] public async Task Exact_detail_is_lazy_and_validates_real_canonical_results()
 {
  var f=new PresentationFixture();var e=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(EsDailyPresentationKind.Evaluation),default);
  var page=Body<EsDailyPresentationPage>(e);var row=Assert.Single(page.Evaluations);
  Assert.Equal(2,f.Transaction.Calls.Count);Assert.Equal("CanonicalReadModelVerified",row.Recording.IntegrityScope);
  Assert.All(row.Operators,s=>Assert.Equal("Observed",s.ChecksProjection));Assert.True(row.RiskApproved);
  Assert.Equal(0,row.Financial.ActualReceiptCount);Assert.Equal("NotObserved",row.Financial.ObservationState);
 }
 [Fact] public async Task Readonly_snapshot_is_separate_one_query_operation()
 {
  var f=new PresentationFixture();var e=await f.Reader.ReadProjectionAsync(f.Transaction,f.Query(EsDailyPresentationKind.Snapshot),default);
  var source=Body<EsDailyPresentationSnapshot>(e);Assert.Single(f.Transaction.Calls);
  Assert.Equal(f.Query().EvaluationId,source.EvaluationId);Assert.Equal(source.SnapshotHash,source.ReadonlySnapshot.SnapshotHash);
 }
 [Fact] public async Task Canonical_corruption_is_rejected_instead_of_showing_accepted_legacy_rows()
 {
  var f=new PresentationFixture();f.Transaction.CorruptCanonical=true;
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query(EsDailyPresentationKind.Evaluation),default));
 }
 [Fact] public async Task Oversized_detail_is_rejected_before_deserializing_body()
 {
  var f=new PresentationFixture();f.Transaction.AdvertiseOversized=true;
  await Assert.ThrowsAsync<InvalidDataException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query(EsDailyPresentationKind.Snapshot),default));
 }
 [Fact] public async Task Capabilities_discovery_never_opens_a_transaction()
 {
  var f=new PresentationFixture();var e=await f.Reader.ReadAsync(new(){Kind=EsDailyPresentationKind.Capabilities});
  var capabilities=Body<EsDailyPresentationCapabilities>(e);Assert.Equal(f.Scope.Namespace,capabilities.Namespace);Assert.Equal("ES",capabilities.Root);
 }
 [Fact] public async Task Normal_reader_selects_readonly_transaction_and_never_write_transaction()
 {
  var f=new PresentationFixture();var owner=new PresentationFixture.NeverWrite();var reader=new EsDailyPresentationReader(owner,f.Scope);
  await Assert.ThrowsAsync<NotSupportedException>(()=>reader.ReadAsync(f.Query()));Assert.Equal(1,owner.ReadOnlyCalls);
 }
 [Fact] public async Task Foreign_scope_is_rejected_before_any_query()
 {
  var f=new PresentationFixture();await Assert.ThrowsAsync<ArgumentException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query()with{Namespace="other"},default));Assert.Empty(f.Transaction.Calls);
 }
 [Theory] [InlineData(0)] [InlineData(21)] public async Task Invalid_page_bound_is_rejected_before_any_query(int limit)
 {
  var f=new PresentationFixture();await Assert.ThrowsAsync<ArgumentException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query()with{Limit=limit},default));Assert.Empty(f.Transaction.Calls);
 }
 [Theory] [InlineData("1e18")] [InlineData("001")] [InlineData("9223372036854775808")] public void Nanoseconds_are_exact_int64_strings(string value)=>Assert.Throws<ArgumentException>(()=>EsDailyPresentationScope.Ns(value));
 [Fact] public void Timestamp_above_javascript_integer_precision_is_lossless()
 {
  const string value="1793802780000000001";var t=EsDailyPresentationEncoding.Time("Present",value,"Int64","nanoseconds","UTC");
  var json=JsonSerializer.Serialize(t,PresentationFixture.Json);Assert.Contains('"'+value+'"',json);Assert.Equal(value,t.ExactNanoseconds);
 }
 [Fact] public void Unknown_clock_is_not_falsely_interpreted_as_utc()=>Assert.Equal("Uninterpreted",EsDailyPresentationEncoding.Time("Present","1793802780000000001","Int64","nanoseconds","unknown").Encoding);
 [Fact] public void Oversized_encoded_response_is_rejected_without_cropping()=>Assert.Throws<InvalidDataException>(()=>EsDailyPresentationEncoding.Envelope(new{Explanation=new string('x',262144)},"SummaryPage",262144));
 [Fact] public async Task Existing_scoped_cursor_uses_keyset_and_keeps_full_bodies_lazy()
 {
  var f=new PresentationFixture();var first=Body<EsDailyPresentationPage>(await f.Reader.ReadProjectionAsync(f.Transaction,f.Query()with{Limit=1},default));Assert.True(first.HasMore);
  f.Transaction.Calls.Clear();var next=Body<EsDailyPresentationPage>(await f.Reader.ReadProjectionAsync(f.Transaction,f.Query()with{AfterEvaluationId=first.NextEvaluationId!,Limit=1},default));
  Assert.Equal(2,f.Transaction.Calls.Count);Assert.NotEqual(first.Evaluations[0].EvaluationId,next.Evaluations[0].EvaluationId);
 }
 [Fact] public async Task Unknown_cursor_is_rejected_in_requested_scope()
 {
  var f=new PresentationFixture();await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query()with{AfterEvaluationId="esdaily.eval.v1:"+new string('f',64)},default));Assert.Single(f.Transaction.Calls);
 }
 [Fact] public async Task Caller_cancellation_stops_reads_before_io()
 {
  var f=new PresentationFixture();using var cts=new CancellationTokenSource();cts.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Reader.ReadProjectionAsync(f.Transaction,f.Query(),cts.Token));Assert.Empty(f.Transaction.Calls);
 }
 [Fact] public void Metadata_backfill_copies_original_fields_without_strategy_or_financial_execution()
 {
  var sql=EsDailyPresentationProjectionSql.Create();Assert.Contains("observationCut,value,signalCreatedNs",sql);Assert.Contains("GENERATED ALWAYS",sql);
  Assert.DoesNotContain("event_stream",sql);Assert.DoesNotContain("trade_order",sql);Assert.DoesNotContain("accepted",sql,StringComparison.OrdinalIgnoreCase);
 }
}
