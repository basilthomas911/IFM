using System.Collections.Immutable;
using System.Security.Cryptography;
using IFM.Qualification.EsDailyLiveSource;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using Xunit;

public sealed class LivePreparedPolicyRoundtripTests
{
 [Fact]public void Genuine_published_preparation_binary_roundtrip_binds_actual_auxiliary_graph_before_market_evaluation()
 {
  // A retained genuine capture is immutable test input; its original physical capture
  // time is used only by this offline test. No SDK, database or financial owner runs.
  var path=Environment.GetEnvironmentVariable("IFM_IN04_LIVE_ROUNDTRIP_MANIFEST")??throw new InvalidOperationException("Pinned genuine preparation manifest required.");
  var sha=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
  var manifest=EsDailyBinaryAuditCodec.Decode<LiveSessionPreparationManifest>(File.ReadAllBytes(path));
  var clock=new CaseFeedClock();clock.Advance(manifest.CapturedAtNs);
  var prepared=LivePreparedSession.Load(path,clock,sha);
  var originals=manifest.Templates.Select(LivePreparedSession.Read<EsDailyStrategySnapshot>).ToDictionary(t=>t.Identity.StrategyCode);
  foreach(var template in prepared.Templates){
   var original=originals[template.Identity.StrategyCode];
   var auxiliary=prepared.Auxiliary.Targets[template.Identity.StrategyCode];
   Assert.NotSame(original.Configuration.Value!.CoverageLimits.Value,auxiliary.Configuration!.Value!.CoverageLimits.Value);
   Assert.Same(auxiliary.Configuration.Value.CoverageLimits.Value,template.Configuration.Value!.CoverageLimits.Value);
   Assert.Equal(EsDailyBinaryAuditCodec.Encode(original.Configuration),EsDailyBinaryAuditCodec.Encode(template.Configuration));
   Assert.Equal(EsDailyBinaryAuditCodec.Encode(original.Catalog),EsDailyBinaryAuditCodec.Encode(template.Catalog));
  }
  var context=new EsDailyRuntimePreparedContext(prepared.Templates);var policies=new EsDailyRuntimePreparedPolicies(context);
  var owner=new EsDailyRuntimeCaptureOwner();var at=manifest.CapturedAtNs;const string epoch="Offline.ColdPolicyRoundtrip";
  var trigger=new EsDailySnapshotCaptureTrigger(prepared.Namespace,prepared.EvaluationScope,Guid.NewGuid(),epoch,1,at,at,InstrumentFacts:prepared.Templates[0].InstrumentSession,GeneratedNs:at);
  var view=new EsDailySnapshotSourceView(epoch,1,at,prepared.Templates.ToImmutableDictionary(t=>t.Identity.StrategyCode));
  var routing=new EsDailyStrategyRoutingResult(EsDailyRouteKind.Selected,"OFFLINE.ROUTER_SELECTION","Offline selected route solely to exercise the normal Market Condition with published configuration.",EsDailyStrategyCode.MorningBear,EsDailyRoutePurpose.Entry);
  var group=owner.Capture(trigger,view,context,[prepared.Auxiliary],null,null,null,routing);
  Assert.True(group.TryAdmit(owner));Assert.True(group.TryDispatch(owner));
  var before=EsDailyRuntimeHotPathScope.ForbiddenCalls;
  var result=new EsDailyRuntimeWorkflow(policies,()=>at,256,"Offline.PhysicalCaptureClock").Evaluate(group);
  var market=Assert.Single(result.Decisions.Where(d=>d.Operator==EsDailyOperator.MarketCondition));
  Assert.Equal(EsDailyExecutionStatus.Evaluated,market.ExecutionStatus);
  Assert.StartsWith("MC.",market.ReasonCode);Assert.DoesNotContain("UNPREPARED",market.Explanation,StringComparison.Ordinal);
  Assert.Equal(before,EsDailyRuntimeHotPathScope.ForbiddenCalls);
 }
}

