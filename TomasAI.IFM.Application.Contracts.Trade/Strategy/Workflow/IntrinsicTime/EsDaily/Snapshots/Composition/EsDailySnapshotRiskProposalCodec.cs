using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

/// <summary>Pure proposal from actual composed/sizing evidence. Not a reservation, grant, order or submission receipt.</summary>
public sealed record EsDailySnapshotRiskProposal(string Schema,string EvaluationId,string SnapshotHash,string CompositionDecisionId,
 string CandidateId,string CapturedAuthorityHash,string ConfigurationHash,string FundingRecipeId,string FundingRecipeHash,
 decimal RequiredAllocationCapital,RiskUnitResult Unit,RiskSizingResult Sizing,RiskQuantityFunding Funding,
 string Environment,string AccountAlias,bool SuppliesFinancialAuthority);

/// <summary>Closed financial-model codec. Decimal, integer, enum and UTC tick representations remain explicit and lossless.</summary>
public static class EsDailySnapshotRiskProposalCodec
{
 public const string Version="EsDailySnapshotRiskProposal.v1";
 public const string CheckCode="RM.PURE_SNAPSHOT_PROPOSAL.v1";
 static readonly HashSet<Type> Models=[typeof(EsDailySnapshotRiskProposal),typeof(RiskUnitResult),typeof(RiskSizingResult),typeof(RiskQuantityFunding),typeof(CapacityRequirements),typeof(CapacityExposure),typeof(FinancialEvidenceReference)];
 public static EsDailyCanonicalValue Write(EsDailySnapshotRiskProposal proposal)
 {
  if(proposal.Schema!=Version||proposal.SuppliesFinancialAuthority)throw new InvalidDataException("Pure risk proposal cannot supply financial authority.");
  return Encode(proposal);
 }
 public static EsDailySnapshotRiskProposal Read(EsDailyOperatorResult actualRisk)
 {
  if(actualRisk.Operator!=EsDailyOperator.RiskManagement||actualRisk.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||actualRisk.BusinessDecision!=EsDailyBusinessDecision.RiskApproved)throw new InvalidDataException("Actual RiskApproved evidence required.");
  var proposal=Read(actualRisk.Checks.Single(c=>c.RuleCode==CheckCode).Actual);
  if(proposal.EvaluationId!=actualRisk.Identity.EvaluationId||proposal.SnapshotHash!=actualRisk.SnapshotHash||!actualRisk.PreviousResults.Any(r=>r.Operator==EsDailyOperator.OrderComposition&&r.DecisionId==proposal.CompositionDecisionId))throw new InvalidDataException("Risk proposal upstream/snapshot identity conflict.");return proposal;
 }
 public static EsDailySnapshotRiskProposal Read(EsDailyCanonicalValue value)
 {
  var result=JsonSerializer.Deserialize<EsDailySnapshotRiskProposal>(Decode(value,typeof(EsDailySnapshotRiskProposal)),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Pure risk proposal absent.");
  if(result.Schema!=Version||result.SuppliesFinancialAuthority||result.Sizing.StrategyUnits!=1||result.Sizing.Requirements is null||result.Sizing.Requirements.ContentHash!=FinancialCanonicalHash.Requirements(result.Sizing.Requirements))throw new InvalidDataException("Pure risk proposal schema/requirements conflict.");return result;
 }
 static EsDailyCanonicalValue Encode(object? value)
 {
  if(value is null)return new EsDailyCanonicalValue.Null();
  if(value is string text)return new EsDailyCanonicalValue.String(text);
  if(value is bool flag)return new EsDailyCanonicalValue.Boolean(flag);
  if(value is decimal money)return new EsDailyCanonicalValue.Decimal(money.ToString(CultureInfo.InvariantCulture));
  if(value is int or long or short)return new EsDailyCanonicalValue.Integer(Convert.ToInt64(value,CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
  if(value is Guid id)return new EsDailyCanonicalValue.String(id.ToString("D"));
  if(value is Enum enumeration)return new EsDailyCanonicalValue.String(enumeration.ToString());
  if(value is DateTime utc){if(utc.Kind!=DateTimeKind.Utc)throw new InvalidDataException("Risk model timestamp must be UTC.");return new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("unit",new EsDailyCanonicalValue.String("UTC.Ticks100nsSince0001")),KeyValuePair.Create<string,EsDailyCanonicalValue>("value",new EsDailyCanonicalValue.Integer(utc.Ticks.ToString(CultureInfo.InvariantCulture)))]);}
  if(value is IEnumerable sequence)return new EsDailyCanonicalValue.List(sequence.Cast<object?>().Select(Encode).ToImmutableArray());
  if(!Models.Contains(value.GetType()))throw new InvalidDataException("Undeclared risk model type.");
  return new EsDailyCanonicalValue.Map(Properties(value.GetType()).Select(p=>KeyValuePair.Create(Name(p),Encode(p.GetValue(value)))).ToImmutableArray());
 }
 static PropertyInfo[] Properties(Type type)=>type.GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(p=>p.GetIndexParameters().Length==0).ToArray();
 static string Name(PropertyInfo p)=>JsonNamingPolicy.CamelCase.ConvertName(p.Name);
 static JsonNode? Decode(EsDailyCanonicalValue value,Type type)
 {
  var nullable=Nullable.GetUnderlyingType(type);
  if(value is EsDailyCanonicalValue.Null){if(type.IsValueType&&nullable is null)throw new InvalidDataException("Missing nonnullable risk value.");return null;}
  type=nullable??type;
  if(type==typeof(string)&&value is EsDailyCanonicalValue.String text)return JsonValue.Create(text.Value);
  if(type==typeof(bool)&&value is EsDailyCanonicalValue.Boolean flag)return JsonValue.Create(flag.Value);
  if(type==typeof(decimal)&&value is EsDailyCanonicalValue.Decimal number)return JsonValue.Create(decimal.Parse(EsDailyCanonical.NormalizeDecimal(number.Value),CultureInfo.InvariantCulture));
  if((type==typeof(int)||type==typeof(long)||type==typeof(short))&&value is EsDailyCanonicalValue.Integer integer)return JsonValue.Create(long.Parse(EsDailyCanonical.NormalizeInteger(integer.Value),CultureInfo.InvariantCulture));
  if(type==typeof(Guid)&&value is EsDailyCanonicalValue.String guid)return JsonValue.Create(Guid.ParseExact(guid.Value,"D").ToString("D"));
  if(type.IsEnum&&value is EsDailyCanonicalValue.String enumeration){if(!Enum.GetNames(type).Contains(enumeration.Value,StringComparer.Ordinal))throw new InvalidDataException("Unknown risk enum value.");return JsonValue.Create(enumeration.Value);}
  if(type==typeof(DateTime)&&value is EsDailyCanonicalValue.Map time){var map=time.Entries.ToDictionary(e=>e.Key,e=>e.Value);if(map.Count!=2||map["unit"] is not EsDailyCanonicalValue.String{Value:"UTC.Ticks100nsSince0001"}||map["value"] is not EsDailyCanonicalValue.Integer ticks)throw new InvalidDataException("Risk timestamp unit/representation conflict.");return JsonValue.Create(new DateTime(long.Parse(ticks.Value,CultureInfo.InvariantCulture),DateTimeKind.Utc).ToString("O",CultureInfo.InvariantCulture));}
  var element=type.IsArray?type.GetElementType():type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(ImmutableArray<>)?type.GetGenericArguments()[0]:null;
  if(element is not null&&value is EsDailyCanonicalValue.List list)return new JsonArray(list.Values.Select(item=>Decode(item,element)).ToArray());
  if(!Models.Contains(type)||value is not EsDailyCanonicalValue.Map record)throw new InvalidDataException("Typed risk representation mismatch.");
  var fields=record.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);var properties=Properties(type);if(fields.Count!=properties.Length||properties.Any(p=>!fields.ContainsKey(Name(p))))throw new InvalidDataException("Risk model fields cannot default or be silently discarded.");
  var result=new JsonObject();foreach(var property in properties)result[Name(property)]=Decode(fields[Name(property)],property.PropertyType);return result;
 }
}
