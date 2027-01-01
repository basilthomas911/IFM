using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
public enum EsDailySnapshotProtectionKind { FullTTrailNativeUp, CashDrawdownNativeDown, FullTTrailMidpoint, Trail15ActualFillMinus7_5, FullTThenEntryAtrCostFloor, FullTThenEntryThresholdCostFloor }
/// <summary>Immutable one-unit composition evidence. It is not an order, reservation, grant or fill.</summary>
public sealed record EsDailyComposedSnapshotCandidate(string CandidateId,string Contract,string SnapshotHash,string SelectionDecisionId,string ConfigurationHash,
 int OrderDirection,int MaximumUnits,decimal Multiplier,decimal Tick,decimal SignedLimit,decimal SignedWorst,decimal OneSideEstimatedCost,decimal Notional,decimal PlannedLoss,decimal StressLoss,
 EsDailySnapshotProtectionKind ProtectionKind,decimal TrailDistance,decimal? DrawdownUsd,decimal? LogicalTarget,decimal? ExecutableTarget,decimal? ActualFillTargetOffset,long ValidUntilNs,string NativeExitRule)
{
 public decimal BrokerLegLimitPrice=>OrderDirection*SignedLimit;
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? ExitPolicyVersion {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public decimal? DeclaredRoundTripCostUsd {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? CostModelId {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? CostPriceBasis {get;init;}
}
public static class EsDailyComposedCandidateCodec
{
 public const string Version="EsDailyComposedCandidate.v1";
 public const string SelectedVersion="EsDailyComposedCandidate.v2";
 public const string CheckCode="OC.COMPOSED_SNAPSHOT_CANDIDATE.v1";
 static EsDailyCanonicalValue.String S(string value)=>new(value);
 static EsDailyCanonicalValue.Integer I(long value)=>new(value.ToString(CultureInfo.InvariantCulture));
 static EsDailyCanonicalValue D(decimal? value)=>value is {} v?new EsDailyCanonicalValue.Decimal(v.ToString(CultureInfo.InvariantCulture)):new EsDailyCanonicalValue.Null();
 public static EsDailyCanonicalValue.Map Write(EsDailyComposedSnapshotCandidate c){var fields=new Dictionary<string,EsDailyCanonicalValue>(StringComparer.Ordinal){
  ["schema"]=S(c.ExitPolicyVersion is null?Version:SelectedVersion),["candidateId"]=S(c.CandidateId),["contract"]=S(c.Contract),["snapshotHash"]=S(c.SnapshotHash),["selectionDecisionId"]=S(c.SelectionDecisionId),["configurationHash"]=S(c.ConfigurationHash),
  ["orderDirection"]=I(c.OrderDirection),["maximumUnits"]=I(c.MaximumUnits),["multiplier"]=D(c.Multiplier),["tick"]=D(c.Tick),["signedLimit"]=D(c.SignedLimit),["signedWorst"]=D(c.SignedWorst),
  ["oneSideEstimatedCost"]=D(c.OneSideEstimatedCost),["notional"]=D(c.Notional),["plannedLoss"]=D(c.PlannedLoss),["stressLoss"]=D(c.StressLoss),["protectionKind"]=S(c.ProtectionKind.ToString()),["trailDistance"]=D(c.TrailDistance),
  ["drawdownUsd"]=D(c.DrawdownUsd),["logicalTarget"]=D(c.LogicalTarget),["executableTarget"]=D(c.ExecutableTarget),["actualFillTargetOffset"]=D(c.ActualFillTargetOffset),["validUntilNs"]=I(c.ValidUntilNs),["nativeExitRule"]=S(c.NativeExitRule)};
  if(c.ExitPolicyVersion is{} policy){fields.Add("exitPolicyVersion",S(policy));fields.Add("declaredRoundTripCostUsd",D(c.DeclaredRoundTripCostUsd));fields.Add("costModelId",c.CostModelId is{} model?S(model):new EsDailyCanonicalValue.Null());fields.Add("costPriceBasis",c.CostPriceBasis is{} basis?S(basis):new EsDailyCanonicalValue.Null());}
  else if(c.DeclaredRoundTripCostUsd is not null||c.CostModelId is not null||c.CostPriceBasis is not null||c.ProtectionKind is EsDailySnapshotProtectionKind.FullTThenEntryAtrCostFloor or EsDailySnapshotProtectionKind.FullTThenEntryThresholdCostFloor)throw new InvalidDataException("Selected candidate facts require version2.");return new(fields.ToImmutableArray());}
 public static EsDailyComposedSnapshotCandidate Read(EsDailyOperatorResult composition)
 {
  if(composition.Operator!=EsDailyOperator.OrderComposition||composition.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||composition.BusinessDecision!=EsDailyBusinessDecision.Composed)throw new InvalidDataException("Actual Composed operator evidence required.");
  var check=composition.Checks.Single(c=>c.RuleCode==CheckCode);var candidate=Read(check.Actual);
  if(candidate.SnapshotHash!=composition.SnapshotHash||!composition.PreviousResults.Any(r=>r.Operator==EsDailyOperator.TradeSelection&&r.DecisionId==candidate.SelectionDecisionId))throw new InvalidDataException("Composed candidate snapshot/selection link conflict.");
  return candidate;
 }
 public static EsDailyComposedSnapshotCandidate Read(EsDailyCanonicalValue value)
 {
  if(value is not EsDailyCanonicalValue.Map map)throw new InvalidDataException("Typed candidate map required.");var fields=map.Entries.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
  string Text(string name)=>fields[name] is EsDailyCanonicalValue.String text?text.Value:throw new InvalidDataException(name+": string required.");
  long Integer(string name)=>fields[name] is EsDailyCanonicalValue.Integer n?long.Parse(EsDailyCanonical.NormalizeInteger(n.Value),CultureInfo.InvariantCulture):throw new InvalidDataException(name+": exact integer required.");
  decimal? Optional(string name)=>fields[name] switch{EsDailyCanonicalValue.Null=>null,EsDailyCanonicalValue.Decimal number=>decimal.Parse(EsDailyCanonical.NormalizeDecimal(number.Value),CultureInfo.InvariantCulture),_=>throw new InvalidDataException(name+": exact decimal or explicit null required.")};
  decimal Number(string name)=>Optional(name)??throw new InvalidDataException(name+": decimal required.");
  var selected=Text("schema")==SelectedVersion;
  if(selected?fields.Count!=28:fields.Count!=24||Text("schema")!=Version)throw new InvalidDataException("Unsupported candidate schema/field set.");
  var result=new EsDailyComposedSnapshotCandidate(Text("candidateId"),Text("contract"),Text("snapshotHash"),Text("selectionDecisionId"),Text("configurationHash"),checked((int)Integer("orderDirection")),checked((int)Integer("maximumUnits")),Number("multiplier"),Number("tick"),Number("signedLimit"),Number("signedWorst"),Number("oneSideEstimatedCost"),Number("notional"),Number("plannedLoss"),Number("stressLoss"),Enum.Parse<EsDailySnapshotProtectionKind>(Text("protectionKind"),false),Number("trailDistance"),Optional("drawdownUsd"),Optional("logicalTarget"),Optional("executableTarget"),Optional("actualFillTargetOffset"),Integer("validUntilNs"),Text("nativeExitRule"));
  if(selected){string? Maybe(string key)=>fields[key] is EsDailyCanonicalValue.Null?null:Text(key);result=result with{ExitPolicyVersion=Text("exitPolicyVersion"),DeclaredRoundTripCostUsd=Optional("declaredRoundTripCostUsd"),CostModelId=Maybe("costModelId"),CostPriceBasis=Maybe("costPriceBasis")};}
  if(result.OrderDirection is not (-1 or 1)||result.MaximumUnits<1||result.Multiplier<=0||result.Tick<=0||!Enum.IsDefined(result.ProtectionKind)||
   (selected?!(EsDailyExitPolicyVersions.IsMorningBullDual(result.ExitPolicyVersion)&&result.ProtectionKind==(EsDailyExitPolicyVersions.IsEntryThresholdDual(result.ExitPolicyVersion)?EsDailySnapshotProtectionKind.FullTThenEntryThresholdCostFloor:EsDailySnapshotProtectionKind.FullTThenEntryAtrCostFloor)&&result.OrderDirection==1&&result.DrawdownUsd is null&&result.DeclaredRoundTripCostUsd is >=0&&!string.IsNullOrWhiteSpace(result.CostModelId)&&!string.IsNullOrWhiteSpace(result.CostPriceBasis)||result.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750&&result.ProtectionKind==EsDailySnapshotProtectionKind.CashDrawdownNativeDown&&result.OrderDirection==-1&&result.DrawdownUsd==1750m&&result.TrailDistance==35m&&result.DeclaredRoundTripCostUsd is null&&result.CostModelId is null&&result.CostPriceBasis is null):result.ProtectionKind is EsDailySnapshotProtectionKind.FullTThenEntryAtrCostFloor or EsDailySnapshotProtectionKind.FullTThenEntryThresholdCostFloor))throw new InvalidDataException("Malformed composed candidate representation.");return result;
 }
}


