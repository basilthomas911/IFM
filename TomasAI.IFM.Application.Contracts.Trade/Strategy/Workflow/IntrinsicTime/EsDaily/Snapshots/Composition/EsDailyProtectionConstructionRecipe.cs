using System.Collections.Immutable;
using System.Globalization;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

/// <summary>Declared order-construction semantics only. It grants no fill-monitor or financial execution readiness.</summary>
public sealed record EsDailyProtectionConstructionRecipe(string Schema,EsDailyStrategyCode StrategyCode,string PolicyId,
 string ProfileId,string ProfilePayloadSha256,string ConfigurationSha256,string ImplementationSha256,Guid ImplementationMvid,
 decimal? PublishedDrawdownUsd,string ContentHash,bool SuppliesExecutionReadiness=false)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? ExitPolicyVersion {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public decimal? DeclaredRoundTripCostUsd {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? CostModelId {get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public string? CostPriceBasis {get;init;}
}
public static class EsDailyProtectionConstructionRecipeCodec
{
 public const string Version="ES.Daily.ProtectionConstruction.v1";
 public const string SelectedVersion="ES.Daily.ProtectionConstruction.v2";
 public const string ExtensionKey="ES.Daily.ResolvedProtectionConstruction.v1";
 public static readonly EsDailyCanonicalLimits Limits=new(32,64*1024,128);
 public static EsDailyProtectionConstructionRecipe Seal(EsDailyProtectionConstructionRecipe value,EsDailyCanonicalLimits limits)=>value with{ContentHash=EsDailyCanonical.Hash(Write(value,false),limits)};
 public static EsDailyCanonicalValue.Map Write(EsDailyProtectionConstructionRecipe value,bool includeHash=true)
 {
  var fields=new Dictionary<string,EsDailyCanonicalValue>{{"schema",new EsDailyCanonicalValue.String(value.Schema)},{"provenanceKind",new EsDailyCanonicalValue.String("CodeOwned")},{"scope",new EsDailyCanonicalValue.String("OrderConstructionOnly")},{"strategyCode",new EsDailyCanonicalValue.String(value.StrategyCode.ToString())},{"policyId",new EsDailyCanonicalValue.String(value.PolicyId)},{"profileId",new EsDailyCanonicalValue.String(value.ProfileId)},{"profilePayloadSha256",new EsDailyCanonicalValue.String(value.ProfilePayloadSha256)},{"configurationSha256",new EsDailyCanonicalValue.String(value.ConfigurationSha256)},{"implementationSha256",new EsDailyCanonicalValue.String(value.ImplementationSha256)},{"implementationMvid",new EsDailyCanonicalValue.String(value.ImplementationMvid.ToString("D"))},{"publishedDrawdownUsd",value.PublishedDrawdownUsd is {} amount?new EsDailyCanonicalValue.Decimal(amount.ToString(CultureInfo.InvariantCulture)):new EsDailyCanonicalValue.Null()},{"suppliesExecutionReadiness",new EsDailyCanonicalValue.Boolean(value.SuppliesExecutionReadiness)}};
  if(value.Schema==SelectedVersion){fields.Add("exitPolicyVersion",value.ExitPolicyVersion is{} policy?new EsDailyCanonicalValue.String(policy):new EsDailyCanonicalValue.Null());fields.Add("declaredRoundTripCostUsd",value.DeclaredRoundTripCostUsd is{} cost?new EsDailyCanonicalValue.Decimal(cost.ToString(CultureInfo.InvariantCulture)):new EsDailyCanonicalValue.Null());fields.Add("costModelId",value.CostModelId is{} model?new EsDailyCanonicalValue.String(model):new EsDailyCanonicalValue.Null());fields.Add("costPriceBasis",value.CostPriceBasis is{} basis?new EsDailyCanonicalValue.String(basis):new EsDailyCanonicalValue.Null());}
  else if(value.ExitPolicyVersion is not null||value.DeclaredRoundTripCostUsd is not null||value.CostModelId is not null||value.CostPriceBasis is not null)throw new InvalidDataException("Selected exit facts require a version2 construction recipe.");
  if(includeHash)fields.Add("contentHash",new EsDailyCanonicalValue.String(value.ContentHash));return new(fields.ToImmutableArray());
 }
 public static EsDailyProtectionConstructionRecipe Read(EsDailyCanonicalValue node,EsDailyCanonicalLimits limits)
 {
  if(node is not EsDailyCanonicalValue.Map map||map.Entries.Length is not(13 or 17))throw new InvalidDataException("Exact protection construction recipe required.");var fields=map.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
  string Text(string key)=>fields[key] is EsDailyCanonicalValue.String text?text.Value:throw new InvalidDataException(key+": string required.");
  if(Text("provenanceKind")!="CodeOwned"||Text("scope")!="OrderConstructionOnly"||fields["suppliesExecutionReadiness"] is not EsDailyCanonicalValue.Boolean{Value:false})throw new InvalidDataException("Construction recipe cannot claim execution readiness.");
  var amount=fields["publishedDrawdownUsd"] switch{EsDailyCanonicalValue.Null=>(decimal?)null,EsDailyCanonicalValue.Decimal number=>decimal.Parse(EsDailyCanonical.NormalizeDecimal(number.Value),CultureInfo.InvariantCulture),_=>throw new InvalidDataException("Exact published drawdown representation required.")};
  var value=new EsDailyProtectionConstructionRecipe(Text("schema"),Enum.Parse<EsDailyStrategyCode>(Text("strategyCode"),false),Text("policyId"),Text("profileId"),Text("profilePayloadSha256"),Text("configurationSha256"),Text("implementationSha256"),Guid.ParseExact(Text("implementationMvid"),"D"),amount,Text("contentHash"));
  if(value.Schema==SelectedVersion){string? Optional(string key)=>fields[key] is EsDailyCanonicalValue.Null?null:Text(key);var cost=fields["declaredRoundTripCostUsd"] switch{EsDailyCanonicalValue.Null=>(decimal?)null,EsDailyCanonicalValue.Decimal n=>decimal.Parse(EsDailyCanonical.NormalizeDecimal(n.Value),CultureInfo.InvariantCulture),_=>throw new InvalidDataException("Round-trip cost must be decimal or null.")};value=value with{ExitPolicyVersion=Optional("exitPolicyVersion"),DeclaredRoundTripCostUsd=cost,CostModelId=Optional("costModelId"),CostPriceBasis=Optional("costPriceBasis")};}
  if((value.Schema==Version?fields.Count!=13:value.Schema!=SelectedVersion||fields.Count!=17)||!Enum.IsDefined(value.StrategyCode)||string.IsNullOrWhiteSpace(value.ProfileId)||string.IsNullOrWhiteSpace(value.PolicyId)||value.ImplementationMvid==Guid.Empty||!Digest(value.ProfilePayloadSha256)||!Digest(value.ConfigurationSha256)||!Digest(value.ImplementationSha256)||value.ContentHash!=EsDailyCanonical.Hash(Write(value,false),limits))throw new InvalidDataException("Protection recipe version/profile/implementation/hash conflict.");
  if(value.Schema==SelectedVersion&&!(value.StrategyCode==EsDailyStrategyCode.MorningBull&&EsDailyExitPolicyVersions.IsMorningBullDual(value.ExitPolicyVersion)&&value.DeclaredRoundTripCostUsd is >=0&&!string.IsNullOrWhiteSpace(value.CostModelId)&&!string.IsNullOrWhiteSpace(value.CostPriceBasis)&&value.PublishedDrawdownUsd is null||value.StrategyCode==EsDailyStrategyCode.MorningBear&&value.ExitPolicyVersion==EsDailyExitPolicyVersions.MorningBear1750&&value.PublishedDrawdownUsd==1750m&&value.DeclaredRoundTripCostUsd is null&&value.CostModelId is null&&value.CostPriceBasis is null))throw new InvalidDataException("Selected protection recipe policy/cost conflict.");return value;
 }
 static bool Digest(string value)=>value.Length==64&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

