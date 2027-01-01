using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

/// <summary>Captured calculation inputs only. This is not a live grant, reservation or spending authority.</summary>
public sealed record EsDailyCapturedRiskAuthority(string Namespace,string EvaluationScopeId,string Contract,string AccountAlias,
 string ProducerVersion,string ProvenanceKind,bool AllScopesCaptured,EsDailySourceReceipt Receipt,RiskSizingAuthority Authority);
public static class EsDailyCapturedRiskAuthorityCodec
{
 public const string ExtensionKey="ES.Daily.CapturedRiskSizingAuthority.v1";
 public const string Version="EsDailyCapturedRiskSizingAuthority.v1";
 static EsDailyCanonicalValue.String S(string v)=>new(v);
 static EsDailyCanonicalValue.Integer I(long v)=>new(v.ToString(CultureInfo.InvariantCulture));
 static EsDailyCanonicalValue.Decimal D(decimal v)=>new(v.ToString(CultureInfo.InvariantCulture));
 static EsDailyCanonicalValue.Map M(params (string Key,EsDailyCanonicalValue Value)[] entries)=>new(entries.Select(e=>KeyValuePair.Create(e.Key,e.Value)).ToImmutableArray());
 public static EsDailyCanonicalValue Write(EsDailyCapturedRiskAuthority input)
 {
  var a=input.Authority;
  if(a.EvaluatedAtUtc.Kind!=DateTimeKind.Utc||a.ValidUntilUtc.Kind!=DateTimeKind.Utc)throw new InvalidDataException("Captured authority must declare UTC model timestamps.");
  return M(("schema",S(Version)),("namespace",S(input.Namespace)),("evaluationScopeId",S(input.EvaluationScopeId)),("contract",S(input.Contract)),("accountAlias",S(input.AccountAlias)),
   ("producerVersion",S(input.ProducerVersion)),("provenanceKind",S(input.ProvenanceKind)),("allScopesCaptured",new EsDailyCanonicalValue.Boolean(input.AllScopesCaptured)),
   ("receipt",EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(input.Receipt,EsDailySnapshotJson.CreateOptions()))),
   ("moneyUnit",S("USD")),("modelTimeUnit",S("UTC.Ticks100nsSince0001")),
   ("authority",M(("portfolioId",I(a.PortfolioId)),("fundId",I(a.FundId)),("deployment",M(("kind",S(a.DeploymentKey.Kind.ToString())),("id",S(a.DeploymentKey.Id.ToString("D"))),("version",I(a.DeploymentKey.Version)))),
    ("underlyingId",S(a.UnderlyingId)),("availableCash",D(a.AvailableCash)),("riskCapital",D(a.RiskCapital)),("perTradeLossBudget",D(a.PerTradeLossBudget)),
    ("limits",new EsDailyCanonicalValue.List(a.Limits.Select(l=>(EsDailyCanonicalValue)M(("scopeKind",S(l.ScopeKind.ToString())),("scopeKey",S(l.ScopeKey)),("measure",S(l.Measure.ToString())),("unit",S(l.Unit.ToString())),("maximum",D(l.Maximum)),("enabled",new EsDailyCanonicalValue.Boolean(l.Enabled)))).ToImmutableArray())),
    ("usage",new EsDailyCanonicalValue.List(a.Usage.Select(u=>(EsDailyCanonicalValue)M(("scopeKind",S(u.ScopeKind.ToString())),("scopeKey",S(u.ScopeKey)),("measure",S(u.Measure.ToString())),("unit",S(u.Unit.ToString())),("held",D(u.Held)),("working",D(u.Working)),("position",D(u.Position)))).ToImmutableArray())),
    ("evaluatedAtUtcTicks",I(a.EvaluatedAtUtc.Ticks)),("validUntilUtcTicks",I(a.ValidUntilUtc.Ticks)),("environment",S(a.Environment)))));
 }
 static readonly ConditionalWeakTable<EsDailyCanonicalValue,EsDailyCapturedRiskAuthority> preparedAuthority=new();
 /// <summary>Decode a changed immutable financial version once, on its financial publisher.</summary>
 public static void PrepareCached(EsDailyCanonicalValue value)
 {
  Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("FinancialAuthority.PrepareCached");
  _=preparedAuthority.GetValue(value,ReadUncached);
 }
 public static EsDailyCapturedRiskAuthority Read(EsDailyCanonicalValue value)
  =>preparedAuthority.TryGetValue(value,out var ready)?ready:ReadUncached(value);
 static EsDailyCapturedRiskAuthority ReadUncached(EsDailyCanonicalValue value)
 {
  Runtime.EsDailyRuntimeHotPathScope.RequireBoundary("FinancialAuthority.Decode");
  var root=Map(value,12);if(Text(root,"schema")!=Version||Text(root,"moneyUnit")!="USD"||Text(root,"modelTimeUnit")!="UTC.Ticks100nsSince0001")throw new InvalidDataException("Unsupported captured-authority representation.");
  var a=Map(root["authority"],12);var deployment=Map(a["deployment"],3);
  var key=new CatalogKey(EnumValue<StrategyCatalogKind>(deployment,"kind"),Guid.ParseExact(Text(deployment,"id"),"D"),checked((int)Integer(deployment,"version")));
  var limits=List(a["limits"]).Select(v=>{var l=Map(v,6);return new CapacityLimit(EnumValue<CapacityScopeKind>(l,"scopeKind"),Text(l,"scopeKey"),EnumValue<CapacityMeasure>(l,"measure"),EnumValue<CapacityUnit>(l,"unit"),Number(l,"maximum"),Boolean(l,"enabled"));}).ToImmutableArray();
  var usage=List(a["usage"]).Select(v=>{var u=Map(v,7);return new CapacityUsed(EnumValue<CapacityScopeKind>(u,"scopeKind"),Text(u,"scopeKey"),EnumValue<CapacityMeasure>(u,"measure"),EnumValue<CapacityUnit>(u,"unit"),Number(u,"held"),Number(u,"working"),Number(u,"position"));}).ToImmutableArray();
  var receipt=JsonSerializer.Deserialize<EsDailySourceReceipt>(JsonSerializer.SerializeToElement(Plain(root["receipt"])),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Captured producer receipt absent.");
  var result=new EsDailyCapturedRiskAuthority(Text(root,"namespace"),Text(root,"evaluationScopeId"),Text(root,"contract"),Text(root,"accountAlias"),Text(root,"producerVersion"),Text(root,"provenanceKind"),Boolean(root,"allScopesCaptured"),receipt,
   new(checked((int)Integer(a,"portfolioId")),checked((int)Integer(a,"fundId")),key,Text(a,"underlyingId"),Number(a,"availableCash"),Number(a,"riskCapital"),Number(a,"perTradeLossBudget"),limits,usage,new DateTime(Integer(a,"evaluatedAtUtcTicks"),DateTimeKind.Utc),new DateTime(Integer(a,"validUntilUtcTicks"),DateTimeKind.Utc),Text(a,"environment")));
  if(string.IsNullOrEmpty(result.ProducerVersion)||result.ProvenanceKind is not ("Recorded" or "SyntheticControlled")||result.Receipt.SourceId.Status!=EsDailyFieldStatus.Present||result.Receipt.SourceVersion.Status!=EsDailyFieldStatus.Present)throw new InvalidDataException("Captured authority requires explicit producer/provenance receipt.");
  _=AvailableNs(result);return result;
 }
 public static bool HasAllRequiredScopes(RiskSizingAuthority a)
 {
  var keys=a.Limits.Select(l=>(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit)).ToHashSet();
  bool Scope(CapacityScopeKind kind,string key,bool contracts)=>new[]{(CapacityMeasure.SettlementCash,CapacityUnit.Usd),(CapacityMeasure.LossCharge,CapacityUnit.Usd),(CapacityMeasure.Margin,CapacityUnit.Usd),(CapacityMeasure.GrossNotional,CapacityUnit.Usd),(CapacityMeasure.PositionSlots,CapacityUnit.Positions)}.All(m=>keys.Contains((kind,key,m.Item1,m.Item2)))&&(!contracts||keys.Contains((kind,key,CapacityMeasure.GrossContracts,CapacityUnit.Contracts)));
  return Scope(CapacityScopeKind.Portfolio,FinancialScopeKeys.Portfolio(a.PortfolioId),false)&&Scope(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(a.FundId),true)&&Scope(CapacityScopeKind.Deployment,FinancialScopeKeys.Deployment(a.DeploymentKey),true)
   &&keys.Contains((CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Delta,CapacityUnit.NormalizedDelta))&&keys.Contains((CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Gamma,CapacityUnit.NormalizedGamma))&&keys.Contains((CapacityScopeKind.Underlying,a.UnderlyingId,CapacityMeasure.Vega,CapacityUnit.NormalizedVega));
 }
 public static long AvailableNs(EsDailyCapturedRiskAuthority value)
 {
  var n=value.Receipt.AvailableNs;
  if(n.Status!=EsDailyFieldStatus.Present||n.Value is not {NumericType:EsDailyNumericType.Int64,Unit:"nanoseconds"} number||!long.TryParse(number.ExactText,NumberStyles.None,CultureInfo.InvariantCulture,out var ns))throw new InvalidDataException("Actual authority publication availability is absent.");return ns;
 }
 public static string Hash(EsDailyCapturedRiskAuthority value,EsDailyCanonicalLimits limits)=>EsDailyCanonical.Hash(Write(value),limits);
 static Dictionary<string,EsDailyCanonicalValue> Map(EsDailyCanonicalValue value,int count){if(value is not EsDailyCanonicalValue.Map m||m.Entries.Length!=count)throw new InvalidDataException("Captured authority map shape conflict.");return m.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);}
 static ImmutableArray<EsDailyCanonicalValue> List(EsDailyCanonicalValue value)=>value is EsDailyCanonicalValue.List l&&!l.Values.IsDefault?l.Values:throw new InvalidDataException("Captured authority list absent.");
 static string Text(Dictionary<string,EsDailyCanonicalValue> map,string key)=>map[key] is EsDailyCanonicalValue.String s?s.Value:throw new InvalidDataException("Captured authority string absent: "+key);
 static long Integer(Dictionary<string,EsDailyCanonicalValue> map,string key)=>map[key] is EsDailyCanonicalValue.Integer i?long.Parse(EsDailyCanonical.NormalizeInteger(i.Value),CultureInfo.InvariantCulture):throw new InvalidDataException("Captured authority Int64 absent: "+key);
 static decimal Number(Dictionary<string,EsDailyCanonicalValue> map,string key)=>map[key] is EsDailyCanonicalValue.Decimal d?decimal.Parse(EsDailyCanonical.NormalizeDecimal(d.Value),CultureInfo.InvariantCulture):throw new InvalidDataException("Captured authority exact Decimal absent: "+key);
 static bool Boolean(Dictionary<string,EsDailyCanonicalValue> map,string key)=>map[key] is EsDailyCanonicalValue.Boolean b?b.Value:throw new InvalidDataException("Captured authority flag absent: "+key);
 static T EnumValue<T>(Dictionary<string,EsDailyCanonicalValue> map,string key)where T:struct,Enum=>Enum.TryParse<T>(Text(map,key),false,out var value)&&Enum.IsDefined(value)?value:throw new InvalidDataException("Captured authority enum unsupported: "+key);
 static object? Plain(EsDailyCanonicalValue value)=>value switch{EsDailyCanonicalValue.Null=>null,EsDailyCanonicalValue.String s=>s.Value,EsDailyCanonicalValue.Integer i=>long.Parse(i.Value,CultureInfo.InvariantCulture),EsDailyCanonicalValue.Boolean b=>b.Value,EsDailyCanonicalValue.Map m=>m.Entries.ToDictionary(p=>p.Key,p=>p.Key=="exactText"&&p.Value is EsDailyCanonicalValue.Integer integer?(object?)integer.Value:p.Key=="exactText"&&p.Value is EsDailyCanonicalValue.Decimal dec?dec.Value:p.Key=="bitsHex"&&p.Value is EsDailyCanonicalValue.Float64 f?f.Bits.ToString("x16",CultureInfo.InvariantCulture):p.Key=="bitsHex"&&p.Value is EsDailyCanonicalValue.Float32 f32?f32.Bits.ToString("x8",CultureInfo.InvariantCulture):Plain(p.Value),StringComparer.Ordinal),EsDailyCanonicalValue.List l=>l.Values.Select(Plain).ToArray(),_=>throw new InvalidDataException("Unsupported receipt structural value.")};
}
