using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
/// <summary>Representation only. No business completeness, readiness or eligibility decisions.</summary>
public static class EsDailyContractStructure
{
 public static bool IsSupported(EsDailySchema? schema,string name)=>schema is not null&&schema.Name==name&&schema.Major==1&&schema.Minor==0&&schema.EncodingVersion=="EsDailyCanonical.v1";
 public static ImmutableArray<string> ValidateSnapshot(EsDailyStrategySnapshot snapshot,EsDailyCanonicalLimits? limits=null)
 {
  var errors=ImmutableArray.CreateBuilder<string>();var id=snapshot.Identity;
  if(id is null){errors.Add("identity:missing");return errors.ToImmutable();}
  if(!IsSupported(id.Schema,"EsDailyStrategySnapshot"))errors.Add("schema:technical-incompatibility");
  if(string.IsNullOrEmpty(id.Namespace)||string.IsNullOrEmpty(id.EvaluationScopeId)||string.IsNullOrEmpty(id.BuilderVersion)||id.OriginalTriggerId==Guid.Empty)errors.Add("identity:technical-component-missing");
  if(id.Horizon!="Daily"||!Enum.IsDefined(id.StrategyCode))errors.Add("identity:unsupported-target-or-horizon");
  foreach(var pair in new[]{(id.EvaluationId,"esdaily.eval.v1:"),(id.SnapshotId,"esdaily.snapshot.v1:"),(id.GroupId,"esdaily.group.v1:")})if(pair.Item1 is null||!Regex.IsMatch(pair.Item1,"^"+Regex.Escape(pair.Item2)+"[0-9a-f]{64}$"))errors.Add("identity:invalid-derived-id");
  if(limits is not null&&errors.Count==0){var strategy=id.StrategyCode.ToString();if(id.EvaluationId!=EsDailyCanonicalIdentity.EvaluationId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,strategy,limits)||id.SnapshotId!=EsDailyCanonicalIdentity.SnapshotId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,strategy,limits)||id.GroupId!=EsDailyCanonicalIdentity.GroupId(id.Namespace,id.EvaluationScopeId,id.OriginalTriggerId,limits))errors.Add("identity:derived-content-conflict");}
  Walk(snapshot,"snapshot",0,errors);return errors.ToImmutable();
 }
 public static ImmutableArray<string> ValidateResult(EsDailyOperatorResult result,EsDailyCanonicalLimits? limits=null)
 {
  var errors=ImmutableArray.CreateBuilder<string>();
  if(!IsSupported(result.Schema,"EsDailyOperatorResult"))errors.Add("schema:technical-incompatibility");
  if(result.Identity is null)errors.Add("result:identity-missing");else errors.AddRange(ValidateSnapshot(new(){Identity=result.Identity},limits));
  if(string.IsNullOrEmpty(result.DecisionId)||string.IsNullOrEmpty(result.EvaluatorVersion)||string.IsNullOrEmpty(result.ReasonCode)||string.IsNullOrEmpty(result.Explanation))errors.Add("result:required-reporting-field-missing");
  if(result.SnapshotHash is null||!Regex.IsMatch(result.SnapshotHash,"^[0-9a-f]{64}$"))errors.Add("result:snapshot-hash-invalid");
  Walk(result,"result",0,errors);
  if(!Enum.IsDefined(result.Operator)||!Enum.IsDefined(result.ExecutionStatus)||!Enum.IsDefined(result.RecordingIdentity))errors.Add("result:unknown-enum");
  if(result.ExecutionStatus is EsDailyExecutionStatus.Pending or EsDailyExecutionStatus.Running){if(result.BusinessDecision is not null)errors.Add("result:control-has-business-decision");}
  else if(result.ExecutionStatus!=EsDailyExecutionStatus.Evaluated){if(result.BusinessDecision!=EsDailyBusinessDecision.NoDecision)errors.Add("result:operational-terminal-requires-NoDecision");if(result.ExecutionStatus==EsDailyExecutionStatus.NotExecuted&&result.RecordingIdentity!=EsDailyRecordingIdentity.Controller)errors.Add("result:not-executed-requires-controller");}
  else
  {
   if(result.RecordingIdentity!=EsDailyRecordingIdentity.Actor)errors.Add("result:controller-cannot-evaluate");
   var positive=result.Operator switch{EsDailyOperator.RegimeDiscovery or EsDailyOperator.MarketCondition=>EsDailyBusinessDecision.Eligible,EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,_=>EsDailyBusinessDecision.RiskApproved};var d=result.BusinessDecision;
   var negative=d is EsDailyBusinessDecision.NotEligible or EsDailyBusinessDecision.NotApplicable or EsDailyBusinessDecision.InputUnavailable or EsDailyBusinessDecision.ConfigurationUnavailable;
   if(d!=positive&&!negative&&!(d==EsDailyBusinessDecision.BlockedByUpstream&&result.Operator!=EsDailyOperator.RegimeDiscovery))errors.Add("result:illegal-stage-decision");
   if(d==EsDailyBusinessDecision.BlockedByUpstream&&result.PreviousResults.IsEmpty)errors.Add("result:blocked-without-upstream-reference");
  }
  return errors.ToImmutable();
 }
 public static ImmutableArray<string> ValidateTerminalResult(EsDailyOperatorResult result,EsDailyCanonicalLimits? limits=null)
 {
  var errors=ValidateResult(result,limits);return result.ExecutionStatus is EsDailyExecutionStatus.Pending or EsDailyExecutionStatus.Running?errors.Add("result:control-cannot-occupy-terminal-slot"):errors;
 }
 static void Walk(object? value,string path,int depth,ImmutableArray<string>.Builder errors)
 {
  if(value is null or string or Enum or Guid or DateOnly or DateTime or DateTimeOffset or TimeSpan or TimeOnly or decimal||value.GetType().IsPrimitive)return;
  if(depth>64){errors.Add(path+":structural-depth-limit");return;}
  if(value is EsDailyNumber n)
  {
   if(!Enum.IsDefined(n.NumericType)){errors.Add(path+":unknown-numeric-type");return;}
   var valid=n.NumericType switch{EsDailyNumericType.Int64=>n.BitsHex is null&&long.TryParse(n.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _)&&Regex.IsMatch(n.ExactText!,"^-?(0|[1-9][0-9]*)$"),EsDailyNumericType.Decimal=>n.BitsHex is null&&n.ExactText is not null&&Regex.IsMatch(n.ExactText,"^-?(0|[1-9][0-9]*)(\\.[0-9]+)?$"),EsDailyNumericType.Float32=>n.ExactText is null&&n.BitsHex is not null&&Regex.IsMatch(n.BitsHex,"^[0-9a-f]{8}$"),_=>n.ExactText is null&&n.BitsHex is not null&&Regex.IsMatch(n.BitsHex,"^[0-9a-f]{16}$")};
   if(!valid||n.Unit is null||n.ProducerVersion is null)errors.Add(path+":invalid-numeric-representation");return;
  }
  var type=value.GetType();
  if(type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(EsDailyField<>))
  {
   var status=(EsDailyFieldStatus)type.GetProperty("Status")!.GetValue(value)!;
   if(!Enum.IsDefined(status))errors.Add(path+":unknown-field-status");
   if(status==EsDailyFieldStatus.Present&&type.GetProperty("Value")!.GetValue(value) is null)errors.Add(path+":present-without-value");
   if(status==EsDailyFieldStatus.NotObserved&&type.GetProperty("KnownThroughWatermark")!.GetValue(value) is null)errors.Add(path+":not-observed-without-watermark");
  }
  if(value is IEnumerable sequence){foreach(var item in sequence)Walk(item,path+"[]",depth+1,errors);return;}
  foreach(var property in type.GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))if(property.GetIndexParameters().Length==0)Walk(property.GetValue(value),path+"."+property.Name,depth+1,errors);
 }
}
