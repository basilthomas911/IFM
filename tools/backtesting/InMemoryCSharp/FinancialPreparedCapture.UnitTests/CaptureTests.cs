using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

public sealed class CaptureTests
{
 const string Fixture="D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/short-morning-bull-profit-v4/fixture/case.json";
 static readonly EsDailyCanonicalLimits Limits=new(128,4194304,100000);
 static readonly string Authority=EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
 static readonly EsDailyCanonicalValue ActualAuthority=new EsDailyCanonicalValue.String("TestOnly.ActualFinancialPublication");
 static readonly EsDailyCanonicalValue SuppliedAuthority=new EsDailyCanonicalValue.String("TestOnly.UntrustedFinancialPublication");
 static (EsDailySnapshotCaptureTrigger Trigger,EsDailySnapshotSourceView Source,EsDailyAuthorizedSnapshotProjection Runtime,EsDailySnapshotAuxiliaryPublication Financial) Arrange(bool missingGuard=false)
 {
  var snapshots=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Fixture),EsDailySnapshotJson.CreateOptions())!.Snapshots;
  var bull=snapshots.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);
  long Number(EsDailyField<EsDailyNumber> field)=>long.Parse(field.Value!.ExactText!);
  var cut=bull.ObservationCut.Value!;var at=Number(cut.KnowledgeCutNs);var epoch=cut.SourceEpoch.Value!;var ordinal=Number(cut.SourceOrdinal);
  var trigger=new EsDailySnapshotCaptureTrigger(bull.Identity.Namespace,bull.Identity.EvaluationScopeId,Guid.NewGuid(),epoch,ordinal,Number(cut.ExchangeEventNs),at,at,at,InstrumentFacts:bull.InstrumentSession);
  var source=new EsDailySnapshotSourceView(epoch,ordinal,at,snapshots.ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>{
   var next=s with{Extensions=s.Extensions.SetItem(Authority,SuppliedAuthority)};
   return missingGuard&&s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull?next with{MorningBull=next.MorningBull with{Value=next.MorningBull.Value! with{Guard=EsDailyField<EsDailyGuardManifest>.Missing("Declared source guard unavailable.")}}}:next;
  }));
  var configuration=bull.Configuration with{Value=bull.Configuration.Value! with{BundleId=EsDailyField<string>.Present("RuntimeOwned.Config")}};
  var catalog=bull.Catalog with{Value=bull.Catalog.Value! with{DeploymentId=EsDailyField<string>.Present("RuntimeOwned.Catalog")}};
  var targets=snapshots.ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>new EsDailySnapshotAuxiliaryTarget{Configuration=configuration,Catalog=catalog,Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add("Test.Runtime.CodeBinding",new EsDailyCanonicalValue.String("ActualCodeBinding"))});
  var runtime=new EsDailyAuthorizedSnapshotProjection("ES20261218",new DateOnly(2026,11,4),"Test.ConfigurationOnly",at,configuration,null,"Configuration only; no history",bull.InstrumentSession,targets);
  var financial=new EsDailySnapshotAuxiliaryPublication(trigger.Namespace,trigger.EvaluationScopeId,"ES20261218","2026-11-04","TestOnly.ActualFinancial",at,0,snapshots.ToImmutableDictionary(s=>s.Identity.StrategyCode,s=>new EsDailySnapshotAuxiliaryTarget{Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(Authority,ActualAuthority)}));
  return(trigger,source,runtime,financial);
 }
 [Fact] public void Runtime_configuration_does_not_mask_source_guard_history_or_preparation()
 {
  var a=Arrange();var legacy=EsDailySnapshotCapture.Capture(a.Trigger,a.Source,Limits,EsDailySnapshotPreparationProjection.CreateIndependent(a.Runtime,a.Trigger));
  Assert.Equal(EsDailyFieldStatus.NotCaptured,legacy.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).MorningBull.Value!.Guard.Status);
  var actual=FinancialPreparedSnapshotCapture.Capture(a.Trigger,a.Source,[],[a.Runtime],a.Financial,Limits);
  foreach(var s in actual){var original=a.Source.Targets[s.Identity.StrategyCode];Assert.Equal(original.Preparation,s.Preparation);Assert.Equal("RuntimeOwned.Config",s.Configuration.Value!.BundleId.Value);Assert.Equal("RuntimeOwned.Catalog",s.Catalog.Value!.DeploymentId.Value);Assert.True(s.Extensions.ContainsKey("Test.Runtime.CodeBinding"));Assert.Equal(ActualAuthority,s.Extensions[Authority]);Assert.Equal(EsDailySnapshotWire.Hash(s,Limits),s.SnapshotHash);}
  var bull=actual.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);Assert.Equal(a.Source.Targets[EsDailyStrategyCode.MorningBull].MorningBull.Value!.Guard,bull.MorningBull.Value!.Guard);Assert.Equal(a.Source.Targets[EsDailyStrategyCode.MorningBull].MorningBull.Value!.History,bull.MorningBull.Value!.History);
 }
 [Fact] public void Truly_missing_source_guard_stays_unavailable()
 {
  var a=Arrange(true);var actual=FinancialPreparedSnapshotCapture.Capture(a.Trigger,a.Source,[],[a.Runtime],a.Financial,Limits);var guard=actual.Single(s=>s.Identity.StrategyCode==EsDailyStrategyCode.MorningBull).MorningBull.Value!.Guard;
  Assert.Equal(EsDailyFieldStatus.NotCaptured,guard.Status);Assert.Null(guard.Value);Assert.Equal("Declared source guard unavailable.",guard.Reason);
 }
 [Fact] public void Supplied_authority_is_removed_and_current_financial_publication_wins()
 {
  var a=Arrange();var supplied=a.Financial with{SourceId="TestOnly.Untrusted",Targets=a.Financial.Targets.ToImmutableDictionary(t=>t.Key,t=>t.Value with{Extensions=t.Value.Extensions.SetItem(Authority,SuppliedAuthority)})};
  var actual=FinancialPreparedSnapshotCapture.Capture(a.Trigger,a.Source,[supplied],[a.Runtime],a.Financial,Limits);Assert.All(actual,s=>Assert.Equal(ActualAuthority,s.Extensions[Authority]));
  var absent=a.Financial with{Targets=a.Financial.Targets.ToImmutableDictionary(t=>t.Key,t=>new EsDailySnapshotAuxiliaryTarget())};
  var withoutActual=FinancialPreparedSnapshotCapture.Capture(a.Trigger,a.Source,[supplied],[a.Runtime],absent,Limits);Assert.All(withoutActual,s=>Assert.False(s.Extensions.ContainsKey(Authority)));
 }
}
