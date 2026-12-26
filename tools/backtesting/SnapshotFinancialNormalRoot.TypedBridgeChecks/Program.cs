using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
var checks=new List<string>();void Require(bool value,string name){if(!value)throw new InvalidDataException(name);checks.Add(name);}
var input=HarnessInputs.Intern(HarnessInputs.Load(@"D:\IFM\Backtesting\TypedHotPath-v1\ab-harness-v1\risk-group-fixture-v1\risk-approved-group.json","ControlledRiskApprovedGroup"))[0];
var first=input.Snapshots[0].ObservationCut.Value!;long L(EsDailyField<EsDailyNumber> n)=>long.Parse(n.Value!.ExactText!,CultureInfo.InvariantCulture);
EsDailySnapshotSourceView View(ImmutableArray<EsDailyStrategySnapshot> facts)=>new(first.SourceEpoch.Value!,L(first.SourceOrdinal),L(first.KnowledgeCutNs),facts.ToImmutableDictionary(s=>s.Identity.StrategyCode));
long now=1793716200000000000;var context=new EsDailyRuntimePreparedContext(input.Snapshots);var policies=new EsDailyRuntimePreparedPolicies(context,TypedProjection.Compatibility());var workflow=new EsDailyRuntimeWorkflow(policies,()=>Interlocked.Add(ref now,100));var owner=new EsDailyRuntimeCaptureOwner();
EsDailyRuntimeGroup Group(ImmutableArray<EsDailyStrategySnapshot> facts)=>owner.Capture(input.Trigger with{OriginalTriggerId=Guid.NewGuid()},View(facts),context);
var group=Group(input.Snapshots);workflow.RefreshCapturedFinancialAuthority(group);var forbidden=EsDailyRuntimeHotPathScope.ForbiddenCalls;var one=workflow.Evaluate(group);
Require(EsDailyRuntimeHotPathScope.ForbiddenCalls==forbidden,"typed calculation has no serialization or hashing boundary calls");
Require(one.DecisionCount==20&&one.Decisions.Count(d=>d.BusinessDecision==EsDailyBusinessDecision.RiskApproved)==1,"actual typed group produces twenty decisions and one risk approval");
var proposal=(EsDailyRuntimeRiskProposal)one.Decisions.Single(d=>d.BusinessDecision==EsDailyBusinessDecision.RiskApproved).Payload!;var priorCash=proposal.Captured.Authority.AvailableCash;
var changed=input.Snapshots.Select(s=>{if(!s.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var node))return s;var value=EsDailyCapturedRiskAuthorityCodec.Read(node);return s with{Extensions=s.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(value with{Authority=value.Authority with{AvailableCash=0,RiskCapital=0}}))};}).ToImmutableArray();
var second=Group(changed);workflow.RefreshCapturedFinancialAuthority(second);var two=workflow.Evaluate(second);
Require(two.Decisions.Any(d=>d.ReasonCode=="ES_DAILY.OPPORTUNITY_CONSUMED"),"financial authority refresh preserves consumed opportunity and cannot reopen entries");
Require(proposal.Captured.Authority.AvailableCash==priorCash&&priorCash>0,"previous captured proposal remains immutable after authority refresh");
var otherWorkflow=new EsDailyRuntimeWorkflow(new EsDailyRuntimePreparedPolicies(context,TypedProjection.Compatibility()),()=>Interlocked.Add(ref now,100));var poor=Group(changed);otherWorkflow.RefreshCapturedFinancialAuthority(poor);var poorResult=otherWorkflow.Evaluate(poor);
Console.Error.WriteLine(string.Join(";",poorResult.Decisions.Where(d=>d.Snapshot.Strategy==EsDailyStrategyCode.MorningBull).Select(d=>d.Operator+":"+d.ReasonCode+":"+d.Explanation)));Require(!poorResult.Decisions.Any(d=>d.BusinessDecision==EsDailyBusinessDecision.RiskApproved)&&poorResult.Decisions.Any(d=>d.ReasonCode=="RM.INSUFFICIENT_ALLOCATION_CAPITAL"),"fresh current zero cash authority reaches pure risk assessment");
var active=typeof(EsDailyRuntimeWorkflow).GetField("active",BindingFlags.Instance|BindingFlags.NonPublic)!;active.SetValue(workflow,1);bool rejected=false;try{workflow.RefreshCapturedFinancialAuthority(Group(input.Snapshots));}catch(InvalidOperationException e){rejected=e.Message=="ES_DAILY.RUNTIME_CONCURRENT_TRIGGER";}finally{active.SetValue(workflow,0);}Require(rejected,"authority refresh excludes active evaluation using acquired guard");
var bridge=new FinancialTypedSnapshotBridge(()=>Interlocked.Add(ref now,100),TypedProjection.Compatibility(),"FinancialFixture.PhysicalUtc");var preparedInputs=new FinancialPreparedSnapshotCapture.Inputs(View(input.Snapshots),[]);
var bridgeOne=bridge.Evaluate(input.Trigger,preparedInputs,new(128,4194304,100000));
Require(bridgeOne.Runtime.DecisionCount==20&&bridgeOne.Wire.Decisions.Length==20&&bridgeOne.Wire.Snapshots.Length==4,"bridge materializes all actual typed results only after calculation");
Require(bridgeOne.Wire.Decisions.All(d=>d.ClockDomain=="FinancialFixture.PhysicalUtc"),"typed financial boundary preserves actual physical clock domain");var approvedWire=bridgeOne.Wire.Decisions.Single(d=>d.BusinessDecision==EsDailyBusinessDecision.RiskApproved);var approvedSnapshot=bridgeOne.Wire.Snapshots.Single(s=>s.Identity==approvedWire.Identity);var actualFive=bridgeOne.Wire.Decisions.Where(d=>d.Identity==approvedSnapshot.Identity).ToImmutableArray();Require(new EsDailySnapshotOpeningPreparation().TryPrepare(approvedSnapshot,actualFive,out var request,out var reason)&&request is not null,"existing financial request preparation validates actual typed snapshot and all five linked decisions");Require(bridgeOne.Runtime.Group.Snapshots.All(s=>s.Facts.SnapshotHash is null)&&bridgeOne.Wire.Snapshots.All(s=>s.SnapshotHash is not null),"public hashes exist only in boundary wire snapshots");
var bridgeTwo=bridge.Evaluate(input.Trigger with{OriginalTriggerId=Guid.NewGuid()},preparedInputs with{Source=View(changed)},new(128,4194304,100000));
Require(bridgeTwo.Runtime.Decisions.Any(d=>d.ReasonCode=="ES_DAILY.OPPORTUNITY_CONSUMED"),"run-owned bridge retains one-shot claims over distinct trigger records");
var duplicate=false;try{bridge.Evaluate(input.Trigger,preparedInputs,new(128,4194304,100000));}catch(EsDailyRuntimeDuplicateCaptureException){duplicate=true;}Require(duplicate,"duplicate trigger is not replayed or dispatched twice");
Console.WriteLine(JsonSerializer.Serialize(new{Schema="FinancialTypedBridge.FocusedChecks.v1",Passed=true,Count=checks.Count,Checks=checks,FinancialExecution=false,DevelopmentStarted=false},new JsonSerializerOptions{WriteIndented=true}));




