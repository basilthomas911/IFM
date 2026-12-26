using System.Text.Json;
using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotNormalAuditVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class OfflineCorrespondenceTests
{
 static PrivateSnapshotObservationResult Original(){var options=EsDailySnapshotJson.CreateOptions();options.PropertyNameCaseInsensitive=true;using var artifact=JsonDocument.Parse(File.ReadAllBytes(@"C:\Users\basil\.codex\worktrees\ifm-snapshot-sp02\ifm\.artifacts\sp11b\normal-audit-package-v1\20261219T2358578233120Z\inputs\committed-sources.json"));var path=artifact.RootElement.GetProperty("OriginalAcceptedEvidence").GetProperty("Path").GetString()!;return JsonSerializer.Deserialize<PrivateSnapshotObservationResult>(File.ReadAllBytes(path),options)!;}
 [Fact]public void GenuinePinnedOriginalSourceAndProjectedDataSatisfyCorrespondenceOnly(){var x=Original();NormalAuditOfflineChecks.Correspondence(x,x);}
 [Theory][InlineData("GUID")][InlineData("Revision")][InlineData("EncodedHash")][InlineData("PayloadHash")][InlineData("PayloadBody")][InlineData("Type")][InlineData("Duplicate")]
 public void AlteredOrDuplicatedActualSourceCannotPass(string field)
 {
  var old=Original();var rows=old.SourceEvents.ToArray();var r=rows[0];rows[0]=field switch{"GUID"=>r with{EventId=Guid.NewGuid()},"Revision"=>r with{Revision=r.Revision+1},"EncodedHash"=>r with{EncodedEventSha256=new('a',64)},"PayloadHash"=>r with{PayloadSha256=new('b',64)},"PayloadBody"=>r with{PayloadJson="{}"},"Type"=>r with{Type="foreign"},"Duplicate"=>rows[1],_=>throw new Exception()};Assert.Throws<InvalidDataException>(()=>NormalAuditOfflineChecks.Correspondence(old,old with{SourceEvents=rows}));
 }
 [Fact]public void NewLocalPhysicalEventNumbersAreExplicitlyAllowed(){var old=Original();NormalAuditOfflineChecks.Correspondence(old,old with{SourceEvents=old.SourceEvents.Select((s,i)=>s with{EventVersion=i+1}).ToArray()});}
 [Fact]public void MissingOperatorProjectionIsNotInferredFromSource(){var old=Original();var rows=old.Tables.Select(t=>t.Table=="es_daily_strategy_operator_decision"?t with{Rows=19}:t).ToArray();Assert.Throws<InvalidDataException>(()=>NormalAuditOfflineChecks.Correspondence(old,old with{Tables=rows}));}
 [Fact]public void AlteredSnapshotHashIsNotAccepted(){var old=Original();var rows=old.Evaluations.ToArray();rows[0]=rows[0] with{SnapshotHash=new('a',64)};Assert.Throws<InvalidDataException>(()=>NormalAuditOfflineChecks.Correspondence(old,old with{Evaluations=rows}));}
 [Fact]public void FinancialOrNonReadonlyObservationIsRejected(){var old=Original();Assert.Throws<InvalidDataException>(()=>NormalAuditOfflineChecks.Correspondence(old,old with{ReadOnly=false}));Assert.Throws<InvalidDataException>(()=>NormalAuditOfflineChecks.Correspondence(old,old with{HasFinancialEffects=true}));}
}
