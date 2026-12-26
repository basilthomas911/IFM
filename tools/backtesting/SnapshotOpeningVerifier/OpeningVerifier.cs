using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace Ifm.SnapshotOpeningVerifier;
public sealed record OpeningVerificationInput(EsDailySnapshotCase Case,PrivateSnapshotObservationResult Baseline,PrivateSnapshotObservationResult Actual,CaseNonFinancialEffectProof Effect,JsonObject WorkerExit,JsonObject Physical,JsonObject Controller,JsonObject ProcessExit,JsonObject Scenario,byte[] PreparedEnvelope,JsonObject IndependentOracle);
public sealed record OpeningVerificationReport(string Schema,bool OpeningDecisionAccepted,string[] Failures,int ActualTargets,int ActualOperatorRecords,string FinancialLifecycle,string FillAndClosePnl,string Scope);
public static class OpeningVerifier
{
 static readonly EsDailyCanonicalLimits Limits=new(128,1048576,100000);
 public static void VerifyControllerEvidence(JsonObject controller,Action<bool,string> require)
 {
  require(!controller.ContainsKey("Schema")&&!controller.ContainsKey("ExecutionCompleted")&&!controller.ContainsKey("FinancialLifecycleExecuted")&&controller["schema"]?.GetValue<string>()=="IFM.SP10.OwnedSnapshotControllerExecution.v1"&&controller["executionCompleted"]?.GetValue<bool>()==true&&controller["financialLifecycleExecuted"]?.GetValue<bool>()==false,"CONTROLLER.EXECUTION");
 }
 public static void RequireCaseIdentity(EsDailySnapshotCase c,string rawSha256)
 {
  // Explicit independent input revisions only. A caller-supplied hash cannot authorize another case.
  var logical=rawSha256 switch
  {
   "96a2f03ab7580b6890c2afec69b9fc770761fdeb7512cfed36ced2c5343319d7"=>"7ccf076197b878cb27d780135e423b9b4dfbfa5bf870f8844fc49c979d021c94",
   "279dd37bc6b3c2c99db9a39937babc8a50c46a76aacbd0670cbeaba88ebcdb76"=>"bad15b96f7105c8f0bb38faa1545fe65660f209b71f5e97288bc792b49cea632",
   _=>throw new InvalidDataException("OPENING.CASE.RAW_OR_LOGICAL_IDENTITY")
  };
  if(c.ContentHash!=logical)throw new InvalidDataException("OPENING.CASE.RAW_OR_LOGICAL_IDENTITY");
  var canonical=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(c with{ContentHash=""},EsDailySnapshotJson.CreateOptions()),true),new(128,33554432,100000));
  if(canonical!=c.ContentHash)throw new InvalidDataException("OPENING.CASE.CANONICAL_CONTENT_CHANGED");
 }
 public static OpeningVerificationReport Verify(OpeningVerificationInput input)
 {
  var failures=new List<string>();void Require(bool value,string code){if(!value)failures.Add(code);}
  var c=input.Case;var a=input.Actual;var b=input.Baseline;
  VerifySourceCoverage(c,a.SourceEvents,Require);
  VerifyProcessExit(input.ProcessExit,input.WorkerExit,Require);
  Require(input.Scenario["ExecutionCompleted"]?.GetValue<bool>()==true&&input.Scenario["FinancialPermission"]?.GetValue<bool>()==false&&input.Scenario["RunId"]?.GetValue<string>()==input.WorkerExit["RunId"]?.GetValue<string>()&&input.Scenario["Generation"]?.GetValue<long>()==input.WorkerExit["Generation"]?.GetValue<long>(),"SCENARIO.ACTUAL_COMPLETE_NONFINANCIAL");
  Require(input.Effect.RunId.ToString("D")==input.WorkerExit["RunId"]?.GetValue<string>()&&input.Effect.Generation==input.WorkerExit["Generation"]?.GetValue<long>()&&input.Effect.ProfileManifestSha256==input.WorkerExit["ProfileSha256"]?.GetValue<string>(),"EFFECT.WORKER_SUBJECT");
  Require(c.Profile==EsDailyProfile.SnapshotDecision,"PROFILE.NONFINANCIAL_SNAPSHOT_DECISION");
  Require(c.Snapshots.Length==4&&c.Snapshots.Select(s=>s.Identity.StrategyCode).Distinct().Count()==4,"CASE.FOUR_TARGETS");
  Require(a.CaseId==c.CaseId&&b.CaseId==c.CaseId&&a.Database==b.Database&&a.DatabaseOwner==b.DatabaseOwner,"OBSERVATION.SCOPE");
  Require(a.State=="Complete"&&a.ObservedAllTables&&a.AuditSourceComplete&&a.ReadModelsComplete,"OBSERVATION.COMPLETE");
  Require(b.ObservedAllTables&&b.NoFinancialMutation&&a.NoFinancialMutation&&!a.HasFinancialEffects&&!a.HasUnclassifiedRows&&!b.HasFinancialEffects&&!b.HasUnclassifiedRows&&b.FinancialStateSha256==a.FinancialStateSha256,"FINANCIAL.INDEPENDENT_BEFORE_AFTER");
  Require(!input.Effect.ExecutableFinancialCredentialsBound&&!input.Effect.FinancialAdapterBound&&input.Effect.FinancialEffectAttempts==0&&input.Effect.FinancialMutationsObserved==0&&input.Effect.FinancialStateBeforeSha256==b.FinancialStateSha256&&input.Effect.FinancialStateAfterSha256==a.FinancialStateSha256,"FINANCIAL.EFFECT_PROOF");
  VerifyControllerEvidence(input.Controller,Require);
  Require(input.WorkerExit["SnapshotWorkflowJoined"]?.GetValue<bool>()==true&&input.WorkerExit["FinancialPermission"]?.GetValue<bool>()==false&&input.WorkerExit["InterruptedEvaluation"]?.GetValue<bool>()==false,"WORKER.JOIN_AND_PERMISSION");
  Require(input.Physical["ProfileSha256"]?.GetValue<string>()==input.WorkerExit["ProfileSha256"]?.GetValue<string>()&&input.Physical["PackageSha256"]?.GetValue<string>()==input.WorkerExit["PackageSha256"]?.GetValue<string>(),"WORKER.PHYSICAL_IDENTITY");
  var audit=input.Physical["Audit"]?.AsObject();Require(audit is not null&&audit["Dropped"]?.GetValue<long>()==0&&audit["AppendUnconfirmed"]?.GetValue<long>()==0&&audit["UnjoinedAppends"]?.GetValue<long>()==0,"AUDIT.DRAINED");
  VerifyGroup(a.Evaluations.SelectMany(e=>e.Operators).Where(r=>r.Operator==EsDailyOperator.TradeSelection).ToArray(),Require);
  Require(a.Evaluations.SelectMany(e=>e.Operators).Select(r=>r.DecisionId).Distinct().Count()==20,"ACTUAL.TWENTY_DISTINCT_DECISIONS");
  Require(a.Evaluations.Length==4&&a.Evaluations.Select(e=>e.EvaluationId).Distinct().Count()==4,"ACTUAL.FOUR_TARGETS");
  foreach(var s in c.Snapshots){
   var matches=a.Evaluations.Where(e=>e.EvaluationId==s.Identity.EvaluationId).ToArray();if(matches.Length!=1){Require(false,"TARGET.MISSING_OR_DUPLICATE."+s.Identity.StrategyCode);continue;}var e=matches[0];
   Require(s.SnapshotHash==EsDailySnapshotWire.Hash(s,Limits)&&e.SnapshotHash==s.SnapshotHash&&e.ExpectedSnapshotHash==s.SnapshotHash&&e.Snapshot is not null&&e.Snapshot.Identity==s.Identity&&e.Snapshot.SnapshotHash==s.SnapshotHash&&EsDailySnapshotWire.Hash(e.Snapshot,Limits)==s.SnapshotHash,"SNAPSHOT.IDENTITY_HASH."+s.Identity.StrategyCode);
   Require(e.SnapshotProjected&&e.OperatorsProjected==5&&e.FinalizationProjected&&e.Finalization is not null,"PROJECTION.TERMINAL."+s.Identity.StrategyCode);
   VerifyResults(s,e.Operators,Require);
   if(e.Finalization is{} f){Require(f.Identity==s.Identity&&f.SnapshotHash==s.SnapshotHash&&f.TerminalResults.Length==5&&f.FinancialReceipts.IsEmpty,"FINALIZATION.IDENTITY_OR_FINANCIAL."+s.Identity.StrategyCode);for(var i=0;i<Math.Min(5,e.Operators.Length);i++)Require(i<f.TerminalResults.Length&&f.TerminalResults[i].Operator==e.Operators[i].Operator&&f.TerminalResults[i].DecisionId==e.Operators[i].DecisionId&&f.TerminalResults[i].ContentSha256==Hash(e.Operators[i]),"FINALIZATION.CANONICAL_CHAIN."+s.Identity.StrategyCode+"."+i);}
  }
  try{
   var prepared=EsDailySnapshotRiskInputCodec.Decode(input.PreparedEnvelope);var mb=a.Evaluations.Single(e=>e.Snapshot?.Identity.StrategyCode==EsDailyStrategyCode.MorningBull);Require(prepared.Snapshot.Identity==mb.Snapshot!.Identity&&prepared.Snapshot.SnapshotHash==mb.SnapshotHash&&prepared.ActualResults.Length==5&&prepared.ActualResults.Select(Hash).SequenceEqual(mb.Operators.Select(Hash)),"COLLECTOR.ACTUAL_FIVE_RESULTS");
   var candidate=EsDailyComposedCandidateCodec.Read(prepared.ActualResults.Single(r=>r.Operator==EsDailyOperator.OrderComposition));var proposal=EsDailySnapshotRiskProposalCodec.Read(prepared.ActualResults.Single(r=>r.Operator==EsDailyOperator.RiskManagement));Require(proposal.Sizing.StrategyUnits==1&&!proposal.SuppliesFinancialAuthority,"RISK.ONE_UNIT_NO_AUTHORITY");var expected=input.IndependentOracle["expected"]!.AsObject();
   Require(expected["Contract"]!.GetValue<string>()=="ES20261218"&&expected["OpeningQuantity"]!.GetValue<int>()==1&&expected["OpeningLimitPrice"]!.GetValue<string>()=="6002.25","ORACLE.INDEPENDENT_OPENING_CONSTANTS");
   Require(candidate.Contract==expected["Contract"]!.GetValue<string>()&&candidate.OrderDirection==1&&candidate.MaximumUnits==1&&candidate.BrokerLegLimitPrice==6002.25m,"CANDIDATE.LONG_ONE_6002_25");
   Require(input.Physical["CollectorBytes"]?.GetValue<long>()==input.PreparedEnvelope.Length,"COLLECTOR.ACTUAL_BYTE_COUNT");
  }catch(Exception error)when(error is InvalidDataException or InvalidOperationException or ArgumentException or NullReferenceException){Require(false,"COLLECTOR.OR_ORACLE_INVALID."+error.GetType().Name);}
  return new("IFM.SP10.MorningBullOpeningVerification.v1",failures.Count==0,failures.ToArray(),a.Evaluations.Length,a.Evaluations.Sum(e=>e.Operators.Length),"NotExecuted_NotQualified","NotApplicable_ToOpeningDecisionProfile","Independent post-run immutable evidence only; no runtime inputs, evaluator, strategy or financial execution");
 }
 static string Hash(EsDailyOperatorResult r)=>EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(r,EsDailySnapshotJson.CreateOptions())),Limits);
 public static void VerifyGroup(EsDailyOperatorResult[] selections,Action<bool,string> require)
 {
  require(selections.Length==4,"GROUP.FOUR_PARTICIPANTS");
  foreach(var selection in selections){var g=selection.GroupEvidence;if(g is null){require(false,"GROUP.MISSING");continue;}
   require(g.PolicyId=="RejectSimultaneous.v1"&&g.Roster.SequenceEqual(Enum.GetValues<EsDailyStrategyCode>())&&g.Assessments.Select(a=>a.Identity.StrategyCode).Distinct().Count()==4&&g.Unknown.IsEmpty&&g.Eligible.SequenceEqual([EsDailyStrategyCode.MorningBull])&&g.FinalSelected.SequenceEqual([EsDailyStrategyCode.MorningBull])&&g.ProposedWinner==EsDailyStrategyCode.MorningBull&&g.OutcomeCode=="ES_DAILY.SOLE_CANDIDATE","GROUP.SOLE_MORNING_BULL_NO_UNKNOWNS");
   require(g.GroupId==selection.Identity.GroupId&&g.OriginalTriggerId==selection.Identity.OriginalTriggerId&&g.EvaluationScopeId==selection.Identity.EvaluationScopeId&&g.Namespace==selection.Identity.Namespace,"GROUP.IDENTITY");
   require(g.ConsumptionOutcomes.Count(o=>o.StrategyCode==EsDailyStrategyCode.MorningBull&&o.Disposition=="Consumed"&&o.Receipt.Status==EsDailyFieldStatus.Present)==1,"GROUP.ACTUAL_CLAIM");
   var node=JsonSerializer.SerializeToNode(g,EsDailySnapshotJson.CreateOptions())!.AsObject();node.Remove("contentHash");var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(node)),Limits);require(hash==g.ContentHash,"GROUP.CANONICAL_HASH");
  }
  require(selections.Select(s=>s.GroupEvidence?.ContentHash).Distinct().Count()==1,"GROUP.SAME_RESOLUTION");
 }
 public static void VerifyProcessExit(JsonObject exit,JsonObject reply,Action<bool,string> require)
 {
  require(exit["Version"]?.GetValue<int>()==1&&exit["Contract"]?.GetValue<string>()=="SnapshotObservedProcessExit.v1"&&exit["EvidenceKind"]?.GetValue<string>()=="AuthenticatedRetainedOsProcessHandle"&&exit["ExitCode"]?.GetValue<int>()==0,"PROCESS.ACTUAL_EXIT_ZERO");
  foreach(var field in new[]{"RunId","WorkerToken","ProfileSha256","PackageSha256"})require(exit[field]?.GetValue<string>() is{} v&&v==reply[field]?.GetValue<string>(),"PROCESS.SUBJECT."+field);
  require(exit["Generation"]?.GetValue<long>() is{} g&&g==reply["Generation"]?.GetValue<long>(),"PROCESS.SUBJECT.Generation");
  require(exit["Worker"]?["ProcessId"]?.GetValue<int>()>0&&exit["Worker"]?["ProcessStartedUtcTicks"]?.GetValue<long>()>0&&exit["Observer"]?["ProcessId"]?.GetValue<int>()>0&&exit["ObservingControllerEpoch"]?.GetValue<long>()>0,"PROCESS.ACTUAL_OWNER_IDENTITIES");
 }
 public static void VerifySourceCoverage(EsDailySnapshotCase c,PrivateSnapshotSourceObservation[] sources,Action<bool,string> require)
 {
  foreach(var name in c.RequiredEvents)require(sources.Any(s=>s.PayloadSchema==name),"SOURCE.REQUIRED_EVENT."+name);
 }
 public static void VerifyResults(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult[] records,Action<bool,string> require)
 {
  require(records.Length==5,"RESULT.FIVE."+snapshot.Identity.StrategyCode);var stages=Enum.GetValues<EsDailyOperator>();
  for(var i=0;i<Math.Min(5,records.Length);i++){
   var r=records[i];var mb=snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBull;
   var decision=mb?i switch{0 or 1=>EsDailyBusinessDecision.Eligible,2=>EsDailyBusinessDecision.Selected,3=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved}:i==0?snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBear?EsDailyBusinessDecision.NotEligible:EsDailyBusinessDecision.NotApplicable:EsDailyBusinessDecision.BlockedByUpstream;
   var reason=mb?new[]{"RD.ELIGIBLE","MC.AVAILABLE","ES_DAILY.SOLE_CANDIDATE","OC.COMPOSED","RM.PURE_RISK_APPROVED"}[i]:i==0?snapshot.Identity.StrategyCode==EsDailyStrategyCode.MorningBear?"RD.WAVE_DIRECTION":"RD.OUTSIDE_ENTRY_WINDOW":i==2?"TS.BLOCKED_BY_UPSTREAM":"PIPELINE.UPSTREAM_BLOCKED";
   require(r.Operator==stages[i]&&r.Identity==snapshot.Identity&&r.SnapshotHash==snapshot.SnapshotHash&&!string.IsNullOrWhiteSpace(r.DecisionId)&&r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision==decision&&r.ReasonCode==reason&&!string.IsNullOrWhiteSpace(r.Explanation),"RESULT.EXACT_TUPLE."+snapshot.Identity.StrategyCode+"."+stages[i]);
   require(r.PreviousResults.Length==i,"RESULT.PRIOR_ROSTER."+r.Operator);for(var p=0;p<Math.Min(i,r.PreviousResults.Length);p++)require(r.PreviousResults[p].Operator==stages[p]&&r.PreviousResults[p].DecisionId==records[p].DecisionId&&r.PreviousResults[p].ContentSha256==Hash(records[p]),"RESULT.PRIOR_CANONICAL."+r.Operator+"."+p);
  }
 }
}
