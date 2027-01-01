using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

public sealed record EsDailyRuntimeImplementationCompatibility(string CapturedModulePath,string CapturedModuleSha256,Guid CapturedMvid,string CurrentModuleSha256,Guid CurrentMvid,string QualificationReference,bool PendingQualification=false);

/// <summary>Explicit load/preparation binding. Decoder failures are retained until the relevant rule consumes the value.</summary>
public sealed class EsDailyRuntimePreparedPolicies
{
 internal sealed class Target
 {
  public RiskParameterSet? Risk;public string? RiskHash;public Exception? RiskError;
  public EsDailyProtectionConstructionRecipe? Protection;public Exception? ProtectionError;
  public EsDailyCapturedRiskAuthority? Authority;public Exception? AuthorityError;public EsDailyCanonicalValue? AuthoritySource;
 }
 readonly Dictionary<EsDailyStrategyCode,Target> targets=[];
 readonly Dictionary<EsDailyCanonicalValue.Map,(Dictionary<string,EsDailyCanonicalValue>? Values,Exception? Error)> maps=new(ReferenceEqualityComparer.Instance);
 readonly Dictionary<EsDailyPolicyScalars,Dictionary<string,EsDailyField<EsDailyNumber>[]>> scalars=new(ReferenceEqualityComparer.Instance);
 public EsDailyRuntimePreparedContext Context{get;}
 readonly Guid currentMvid;readonly Guid? compatibleMvid;
 public EsDailyRuntimeImplementationCompatibility? Compatibility{get;}
 public EsDailyRuntimePreparedPolicies(EsDailyRuntimePreparedContext context,EsDailyRuntimeImplementationCompatibility? compatibility=null)
 {
  Context=context;currentMvid=typeof(EsDailyRuntimePreparedPolicies).Assembly.ManifestModule.ModuleVersionId;Compatibility=compatibility;
  if(compatibility is{} allowed){
   if(allowed.CurrentMvid!=currentMvid||allowed.CapturedMvid==Guid.Empty||string.IsNullOrWhiteSpace(allowed.QualificationReference))throw new InvalidDataException("ES_DAILY.RUNTIME_IMPLEMENTATION_COMPATIBILITY_IDENTITY");
   static string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(file));}
   using var prior=File.OpenRead(allowed.CapturedModulePath);using var pe=new PEReader(prior);var metadata=pe.GetMetadataReader();
   if(metadata.GetGuid(metadata.GetModuleDefinition().Mvid)!=allowed.CapturedMvid||Hash(allowed.CapturedModulePath)!=allowed.CapturedModuleSha256||Hash(typeof(EsDailyRuntimePreparedPolicies).Assembly.Location)!=allowed.CurrentModuleSha256)throw new InvalidDataException("ES_DAILY.RUNTIME_IMPLEMENTATION_COMPATIBILITY_BYTES");
   compatibleMvid=allowed.CapturedMvid;
  }
  foreach(var binding in context.Bindings.Values)
  {
   var target=new Target();targets.Add(binding.Strategy,target);
   foreach(var node in binding.Extensions.Values)if(node is EsDailyCanonicalValue.Map map&&!maps.ContainsKey(map))
   {try{maps.Add(map,(map.Entries.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal),null));}catch(ArgumentException error){maps.Add(map,(null,error));}}
   if(binding.Configuration.Value is{} c)
    foreach(var field in new[]{c.CoverageLimits,c.CostSettings,c.RiskSettings,c.FundingSettings,c.QuantitySettings,c.ConstructionSettings,c.PricingSettings,c.RoundingSettings})
     if(field.Value is{} list&&!scalars.ContainsKey(list))scalars.Add(list,list.Items.GroupBy(x=>x.Name,StringComparer.Ordinal).ToDictionary(x=>x.Key,x=>x.Select(v=>v.Value).ToArray(),StringComparer.Ordinal));
   if(binding.Extensions.TryGetValue("ES.Daily.ResolvedRiskPolicy.v1",out var risk)&&risk is EsDailyCanonicalValue.Map riskMap)
   {try{var fields=Map(riskMap);target.Risk=RiskParameterSet.Read(((EsDailyCanonicalValue.String)fields["payloadJson"]).Value);target.RiskHash=target.Risk.Hash();}catch(Exception error)when(error is ArgumentException or InvalidDataException or InvalidCastException or KeyNotFoundException or JsonException or FormatException or OverflowException){target.RiskError=error;}}
   if(binding.Extensions.TryGetValue(EsDailyProtectionConstructionRecipeCodec.ExtensionKey,out var construction))
   {try{target.Protection=EsDailyProtectionConstructionRecipeCodec.Read(construction,EsDailyProtectionConstructionRecipeCodec.Limits);}catch(Exception error)when(error is InvalidDataException or ArgumentException or FormatException or KeyNotFoundException){target.ProtectionError=error;}}
   if(binding.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var authority))
   {target.AuthoritySource=authority;try{target.Authority=EsDailyCapturedRiskAuthorityCodec.Read(authority);}catch(Exception error)when(error is InvalidDataException or ArgumentException or FormatException or KeyNotFoundException or JsonException or OverflowException){target.AuthorityError=error;}}
  }
 }
 /// <summary>Financial owner boundary refresh. No history/configuration reconstruction and no mutation of prior immutable authority records.</summary>
 internal void RefreshCapturedFinancialAuthority(IEnumerable<EsDailyStrategySnapshot> snapshots)
 {
  EsDailyRuntimeHotPathScope.RequireBoundary("Runtime.FinancialAuthorityRefresh");
  var values=snapshots.ToArray();
  if(values.Length>4||values.Select(s=>s.Identity.StrategyCode).Distinct().Count()!=values.Length)throw new InvalidDataException("ES_DAILY.RUNTIME_FINANCIAL_AUTHORITY_ROSTER");
  foreach(var snapshot in values){
   var target=For(snapshot.Identity.StrategyCode);
   snapshot.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var authority);
   if(ReferenceEquals(target.AuthoritySource,authority))continue;
   target.Authority=null;target.AuthorityError=null;target.AuthoritySource=null;
   if(authority is not null){
    target.AuthoritySource=authority;
    try{target.Authority=EsDailyCapturedRiskAuthorityCodec.Read(authority);}
    catch(Exception error)when(error is InvalidDataException or ArgumentException or FormatException or KeyNotFoundException or JsonException or OverflowException){target.AuthorityError=error;}
   }
  }
 }
 internal Target For(EsDailyStrategyCode strategy)=>targets[strategy];
 internal RiskParameterSet Risk(EsDailyStrategyCode strategy){var target=For(strategy);if(target.RiskError is{} error)throw error;return target.Risk??throw new ArgumentException("Prepared risk policy unavailable.");}
 internal bool AcceptsImplementation(Guid id)=>id==currentMvid||compatibleMvid==id;
 internal bool AcceptsImplementation(string id)=>Guid.TryParse(id,out var parsed)&&AcceptsImplementation(parsed);
 internal Dictionary<string,EsDailyCanonicalValue> Map(EsDailyCanonicalValue.Map map)
 {
  if(!maps.TryGetValue(map,out var value))throw new InvalidOperationException("ES_DAILY.RUNTIME_UNPREPARED_POLICY_MAP");
  if(value.Error is{} error)throw new ArgumentException(error.Message);return value.Values!;
 }
 internal EsDailyField<EsDailyNumber> Scalar(EsDailyField<EsDailyPolicyScalars> field,string name)
 {
  var values=EsDailySnapshotRead.Need(field,"PolicyScalars."+name,true);
  if(!scalars.TryGetValue(values,out var index))throw new InvalidOperationException("ES_DAILY.RUNTIME_UNPREPARED_POLICY_SCALARS");
  return index.TryGetValue(name,out var matches)&&matches.Length==1?matches[0]:throw new EsDailySnapshotRead.Unavailable("PolicyScalars."+name,true);
 }
}
