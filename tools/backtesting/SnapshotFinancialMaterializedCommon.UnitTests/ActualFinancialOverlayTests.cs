using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
public sealed class ActualFinancialOverlayTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 static EsDailyStrategySnapshot Template(){var p=new DirectoryInfo(AppContext.BaseDirectory);while(p!=null&&!Directory.Exists(Path.Combine(p.FullName,".artifacts/sp10/provenance-rebound-sp11c-v1")))p=p.Parent;var b=File.ReadAllBytes(Path.Combine(p!.FullName,".artifacts/sp10/provenance-rebound-sp11c-v1/20261220T050720383308Z/opening/case.json"));Assert.Equal("437af1b8d6876c30d5f8e4d79bed8e084cd80c8dbeab65fa256d4bece33b980b",WorkerV2Files.Hash(b));using var d=JsonDocument.Parse(b);return JsonSerializer.Deserialize<EsDailyStrategySnapshot>(d.RootElement.GetProperty("snapshots")[0],EsDailySnapshotJson.CreateOptions())!;}
 static (EsDailyStrategySnapshot S,FinancialActualActionOriginReceipt O,FinancialActualFinancialExport E) Inputs(long remainder)
 {
  var s=Template();var raw=1793802780000001000+remainder;var logical=raw+(remainder==0?0:100-remainder);
  s=s with{ObservationCut=s.ObservationCut with{Value=s.ObservationCut.Value! with{KnowledgeCutNs=s.ObservationCut.Value.KnowledgeCutNs with{Value=s.ObservationCut.Value.KnowledgeCutNs.Value! with{ExactText=raw.ToString()}}}}};
  var subject=new FinancialOwnedSubject(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),"Command.EsDailyStrategySessionCommand.Controlled","1","2","Controlled",s.InstrumentSession.Value!.Contract.Value!);
  var o=new FinancialActualActionOriginReceipt(1,"FinancialActualActionOriginReceipt.v1",subject,Guid.NewGuid(),1407,1406,raw,Guid.NewGuid(),EsDailyFieldStatus.Present,Guid.NewGuid(),1405,raw,Guid.NewGuid(),new('a',64),Guid.NewGuid(),2,subject.SourceSessionId,null);
  var target=new EsDailySnapshotAuxiliaryTarget{Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(FinancialActualFinancialExportRules.AuthorityKey,new EsDailyCanonicalValue.Null())};
  var p=new EsDailySnapshotAuxiliaryPublication(s.Identity.Namespace,s.Identity.EvaluationScopeId,subject.Contract,s.InstrumentSession.Value.ValueDate.Value!,"PortfolioDecisionFinancialState/Unavailable",logical,0,Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(x=>x,_=>target));
  var e=new FinancialActualFinancialExport(1,"FinancialActualFinancialExport.v1",subject,o.ActionId,raw,logical,FinancialActualFinancialExportRules.PublisherType+", ControlledTestOnly",p);return(s,o,e);
 }
 [Theory][InlineData(0)][InlineData(1)][InlineData(99)]
 public void Exact_normal_auxiliary_apply_replaces_stale_authority_with_missing_without_changing_signal_time(long remainder)
 {var(s,o,e)=Inputs(remainder);var a=FinancialActualFinancialExportRules.Apply(s,o,e,Limits);FinancialActualFinancialExportRules.Require(s,a,o,e,Limits);Assert.IsType<EsDailyCanonicalValue.Null>(a.Extensions[FinancialActualFinancialExportRules.AuthorityKey]);Assert.Equal(s.ObservationCut.Value!.SignalCreatedNs,a.ObservationCut.Value!.SignalCreatedNs);Assert.Equal(e.LogicalUtcKnowledgeCutNs.ToString(),a.ObservationCut.Value.KnowledgeCutNs.Value!.ExactText);Assert.Equal(o.ActualAvailableNs,e.OriginalKnowledgeCutNs);}
 [Theory][InlineData("scope")][InlineData("cut")][InlineData("publisher")][InlineData("extraExtension")]
 public void Foreign_scope_time_publisher_or_unrelated_extension_rejects(string fault)
 {var(s,o,e)=Inputs(1);e=fault switch{"scope"=>e with{Publication=e.Publication with{EvaluationScopeId="foreign"}},"cut"=>e with{Publication=e.Publication with{AvailableNs=e.LogicalUtcKnowledgeCutNs-1}},"publisher"=>e with{Publisher="ControlledFakeReady"},_=>e with{Publication=e.Publication with{Targets=e.Publication.Targets.SetItem(s.Identity.StrategyCode,e.Publication.Targets[s.Identity.StrategyCode] with{Extensions=e.Publication.Targets[s.Identity.StrategyCode].Extensions.Add("Unrelated",new EsDailyCanonicalValue.Null())})}}};Assert.Throws<InvalidDataException>(()=>FinancialActualFinancialExportRules.Apply(s,o,e,Limits));}
 [Fact]public void Valid_canonical_business_change_is_rejected_after_real_publisher_overlay()
 {var(s,o,e)=Inputs(0);var a=FinancialActualFinancialExportRules.Apply(s,o,e,Limits);var bad=a with{Configuration=a.Configuration with{Value=a.Configuration.Value! with{Enabled=EsDailyField<EsDailyFlag>.Present(new(false))}}};Assert.Throws<InvalidDataException>(()=>FinancialActualFinancialExportRules.Require(s,bad,o,e,Limits));}
 [Fact]public void Missing_actual_publication_removes_stale_financial_authority_without_inventing_ready()
 {var(s,o,e)=Inputs(0);var a=FinancialActualFinancialExportRules.Apply(s,o,e with{Publication=null},Limits);Assert.Equal(EsDailyFieldStatus.NotCaptured,a.FinancialObservation.Status);Assert.Null(a.FinancialObservation.Value);Assert.IsType<EsDailyCanonicalValue.Null>(a.Extensions[FinancialActualFinancialExportRules.AuthorityKey]);Assert.Equal(s.ObservationCut.Value!.SignalCreatedNs,a.ObservationCut.Value!.SignalCreatedNs);FinancialActualFinancialExportRules.Require(s,a,o,e with{Publication=null},Limits);}
 [Fact]public void Missing_origin_and_publication_remain_missing_in_final_snapshot()
 {var(s,o,e)=Inputs(0);o=o with{ActualApplySequence=0,ActualSourceCausalFrameId=Guid.Empty,Status=EsDailyFieldStatus.NotCaptured,NativeTradeEpoch=Guid.Empty,NativeOrdinal=null,EventNs=null,OriginalCommandId=null,OriginalCommandSha256=null,CommittedEventId=null,CommittedStreamRevision=null,CommittedOwnerStream=null,Reason="No acknowledgement yet"};var a=FinancialActualFinancialExportRules.Apply(s,o,e with{Publication=null},Limits);Assert.Equal(EsDailyFieldStatus.NotCaptured,a.ObservationCut.Value!.SourceOrdinal.Status);Assert.Equal(EsDailyFieldStatus.NotCaptured,a.FinancialObservation.Status);Assert.Equal(s.ObservationCut.Value.SignalCreatedNs,a.ObservationCut.Value.SignalCreatedNs);}
}
