using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Text.Json;
using Ifm.SnapshotNativeIngressMetrics;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.EventModelActor;
[assembly:Xunit.CollectionBehavior(DisableTestParallelization=true)]
public sealed class IngressMeterTests
{
 static AttemptSupervisor Owner(bool bound=true)
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!File.Exists(Path.Combine(root.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json")))root=root.Parent;var bytes=File.ReadAllBytes(Path.Combine(root!.FullName,".artifacts/sp16/native-mapping-owned-recipe-v9/physical-profile.json"));var p=SupervisionProfile.Read(bytes,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));var id=AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),DateTimeOffset.UtcNow,p);return new(p,bound?id.BindRun(Guid.NewGuid(),1):id,_=>{});
 }
 [Fact]public void Actual_frozen_actor_stage_instrument_is_observed_only_under_the_same_original_driving_owner()
 {
  using var owner=Owner();using var capture=new NativeJournalIngressMeters(owner);var type=typeof(MessageOrigins).Assembly.GetType("TomasAI.IFM.Shared.EventModelActor.ActorRuntimeMetrics",true)!;var method=type.GetMethod("RecordStage",BindingFlags.Static|BindingFlags.NonPublic)!;
  method.Invoke(null,[Stopwatch.GetTimestamp(),"persistence",TomasAI.IFM.Shared.EventModelActor.ActorType.Command]);Assert.Equal(0,capture.Snapshot().CapturedMeasurements);
  owner.EnterPhase("SourceJournalDriving");method.Invoke(null,[Stopwatch.GetTimestamp(),"persistence",TomasAI.IFM.Shared.EventModelActor.ActorType.Command]);var result=capture.Snapshot();var cell=Assert.Single(result.Cells);Assert.Equal("ifm.actor.stage.duration",cell.Instrument);Assert.Contains("stage=persistence",cell.Tags);Assert.Contains("actor.type=Command",cell.Tags);Assert.Equal(owner.Identity.RunId,result.RunId);Assert.Equal(owner.Profile.Sha256,result.OriginalProfileSha256);Assert.True(result.Complete);Assert.Equal(0,owner.Snapshot().UnjoinedEffects);Assert.False(result.FinancialAuthorityGranted);
 }
 [Fact]public void Actual_phase_gate_excludes_validation_and_cleanup_without_reclassifying_them_as_dropped_source_metrics()
 {
  using var owner=Owner();using var capture=new NativeJournalIngressMeters(owner);using var meter=new Meter("TomasAI.IFM.CommandAuditPersistence");var h=meter.CreateHistogram<double>("ifm.command_audit.sql.duration","ms");h.Record(10);owner.EnterPhase("SourceJournalDriving");h.Record(20);owner.BeginCleanup();h.Record(30);var r=capture.Snapshot();Assert.Equal(1,r.CapturedMeasurements);Assert.Equal(2,r.ExcludedOutsideDriving);Assert.Equal(20,Assert.Single(r.Cells).TotalMilliseconds);Assert.True(r.Complete);
 }
 [Fact]public void Unknown_meter_and_sensitive_unknown_tags_are_not_retained()
 {
  using var owner=Owner();owner.EnterPhase("SourceJournalDriving");using var capture=new NativeJournalIngressMeters(owner);using var unknown=new Meter("Credentials.Secret");unknown.CreateHistogram<double>("password","ms").Record(1);using var meter=new Meter("TomasAI.IFM.Framework.Messaging.Nats");var h=meter.CreateHistogram<double>("ifm.nats.operation.duration","ms");h.Record(2,new KeyValuePair<string,object?>("password","never-retain-this"),new("operation","request"));var json=JsonSerializer.Serialize(capture.Snapshot());Assert.DoesNotContain("never-retain",json);Assert.Single(capture.Snapshot().Cells);Assert.Equal("operation=request",capture.Snapshot().Cells[0].Tags);
 }
 [Fact]public void Finite_cell_capacity_reports_overflow_without_throwing_into_the_actor()
 {
  using var owner=Owner();owner.EnterPhase("SourceJournalDriving");using var capture=new NativeJournalIngressMeters(owner);using var meter=new Meter("TomasAI.IFM.Shared.EventModelActor");var h=meter.CreateHistogram<double>("ifm.actor.stage.duration","ms");for(var n=0;n<300;n++)h.Record(1,new KeyValuePair<string,object?>("stage","Controlled"+n));var r=capture.Snapshot();Assert.Equal(256,r.Cells.Length);Assert.Equal(44,r.OverflowKeys);Assert.False(r.Complete);Assert.Equal(0,r.CallbackFailures);
 }
 [Fact]public void Invalid_numeric_and_unbounded_or_ambiguous_tag_values_are_rejected_explicitly()
 {
  using var owner=Owner();owner.EnterPhase("SourceJournalDriving");using var capture=new NativeJournalIngressMeters(owner);using var meter=new Meter("TomasAI.IFM.EventLogPersistence");var h=meter.CreateHistogram<double>("ifm.event_log.append.duration","ms");foreach(var v in new[]{double.NaN,double.PositiveInfinity,-1,86400001})h.Record(v);h.Record(1,new KeyValuePair<string,object?>("stage",new string('x',65)));h.Record(1,new KeyValuePair<string,object?>("stage","a;operation=b"));var r=capture.Snapshot();Assert.Equal(6,r.RejectedMeasurements);Assert.Empty(r.Cells);Assert.False(r.Complete);
 }
 [Fact]public void Unbound_owner_cannot_claim_scoped_metrics()
 {using var owner=Owner(false);Assert.Throws<InvalidDataException>(()=>new NativeJournalIngressMeters(owner));}
 [Fact]public void Disposal_stops_observation_and_returned_arrays_cannot_mutate_retained_measurements()
 {
  using var owner=Owner();owner.EnterPhase("SourceJournalDriving");using var capture=new NativeJournalIngressMeters(owner);using var meter=new Meter("TomasAI.IFM.CommandAuditPersistence");var h=meter.CreateHistogram<double>("ifm.command_audit.sql.duration","ms");h.Record(3);var r=capture.Snapshot();r.Cells[0]=r.Cells[0] with{TotalMilliseconds=999};Assert.Equal(3,capture.Snapshot().Cells[0].TotalMilliseconds);capture.Dispose();h.Record(4);Assert.Equal(1,capture.Snapshot().CapturedMeasurements);
 }
}
