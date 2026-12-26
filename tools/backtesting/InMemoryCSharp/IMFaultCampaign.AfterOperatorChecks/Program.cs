using System.Collections.Immutable;using System.IO.Compression;using System.Text.Json;
using Ifm.InMemoryCSharp;using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=2)throw new ArgumentException("<preserved-campaign-evidence-directory> <new-output.json>");var root=Path.GetFullPath(args[0]);var passed=new List<string>();
CampaignCaseResult Read(string stage){using var file=File.OpenRead(Path.Combine(root,"operator.after."+stage+".json.gz"));using var zip=new GZipStream(file,CompressionMode.Decompress);return JsonSerializer.Deserialize<CampaignCaseResult>(zip,EsDailySnapshotJson.CreateOptions())!;}
bool Match(CampaignCaseResult c){var stage=Enum.Parse<EsDailyOperator>(c.CaseName.Split('.').Last());var original=c.Decisions.Single(r=>r.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&r.Operator==stage);return CampaignAfterOperatorExpectation.Matches(stage,original,c.Decisions,c.ObserverFailures,c.HandoffCalls);}
void Check(string name,bool result){if(!result)throw new InvalidDataException(name);passed.Add(name);}
var rd=Read("RegimeDiscovery");var mc=Read("MarketCondition");
foreach(var c in new[]{rd,mc,Read("TradeSelection"),Read("OrderComposition")})Check("Actual fenced "+c.CaseName,Match(c));
Check("Old unsuccessful risk stage is not a valid AFTER-success control",!Match(Read("RiskManagement")));
Check("Observer incident required",!Match(mc with{ObserverFailures=[]}));
Check("No handoff permitted",!Match(mc with{HandoffCalls=1}));
CampaignCaseResult Change(CampaignCaseResult c,EsDailyOperator stage,Func<EsDailyOperatorResult,EsDailyOperatorResult> mutation)=>c with{Decisions=c.Decisions.Select(x=>x.Identity.StrategyCode==EsDailyStrategyCode.MorningBull&&x.Operator==stage?mutation(x):x).ToImmutableArray()};
Check("Original successful decision retained",!Match(Change(mc,EsDailyOperator.MarketCondition,x=>x with{ExecutionStatus=EsDailyExecutionStatus.Failed})));
Check("Trade Selection actual predecessor link required",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>x with{PreviousResults=[]})));
Check("Actual predecessor hash required",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>x with{PreviousResults=x.PreviousResults.SetItem(0,x.PreviousResults[0] with{ContentSha256=new string('a',64)})})));
Check("Composition cannot proceed",!Match(Change(mc,EsDailyOperator.OrderComposition,x=>x with{BusinessDecision=EsDailyBusinessDecision.Composed})));
Check("Risk cannot approve",!Match(Change(mc,EsDailyOperator.RiskManagement,x=>x with{BusinessDecision=EsDailyBusinessDecision.RiskApproved})));
string Hash<T>(T value){var node=(EsDailyCanonicalValue.Map)EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions()));return EsDailyCanonical.Hash(node with{Entries=node.Entries.Where(e=>e.Key!="contentHash").ToImmutableArray()},new(128,1024*1024,100000));}
EsDailyOperatorResult Group(EsDailyOperatorResult x,Func<EsDailySelectionGroupEvidence,EsDailySelectionGroupEvidence> mutate){var g=mutate(x.GroupEvidence!);g=g with{ContentHash=Hash(g)};return x with{GroupEvidence=g};}
Check("Resealed group cannot select a winner",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{FinalSelected=[EsDailyStrategyCode.MorningBull]}))));
Check("Resealed group cannot drop unknown contender",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{Unknown=[]}))));
Check("Resealed group cannot claim eligible candidate",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{Eligible=[EsDailyStrategyCode.MorningBull]}))));
Check("Resealed group cannot propose a winner",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{ProposedWinner=EsDailyStrategyCode.MorningBull}))));
Check("Group assessment preserves the exact upstream proof body",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{Assessments=g.Assessments.Select(a=>a.Identity==x.Identity?a with{UpstreamResults=[]}:a).ToImmutableArray()}))));
Check("Foreign group scope rejected",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>Group(x,g=>g with{EvaluationScopeId="foreign"}))));
Check("RD branch keeps blocked-by-upstream decision",!Match(Change(rd,EsDailyOperator.TradeSelection,x=>x with{BusinessDecision=EsDailyBusinessDecision.InputUnavailable,ReasonCode="ES_DAILY.SELECTION_GROUP_UNAVAILABLE"})));
Check("MC branch keeps unknown/input-unavailable decision",!Match(Change(mc,EsDailyOperator.TradeSelection,x=>x with{BusinessDecision=EsDailyBusinessDecision.BlockedByUpstream,ReasonCode="TS.BLOCKED_BY_UPSTREAM"})));
var result=new{Schema="IM07.AfterOperatorOracle.FocusedChecks.v1",Passed=true,Checks=passed.Count,Results=passed,ActualArtifactsReused=true,CampaignExecuted=false,FinancialEffects=false,WorkflowBusinessCodeChanged=false,OriginalExecutionOutcomesPreserved=true};using(var output=new FileStream(Path.GetFullPath(args[1]),FileMode.CreateNew)){JsonSerializer.Serialize(output,result,new JsonSerializerOptions{WriteIndented=true});}Console.WriteLine(JsonSerializer.Serialize(result));
