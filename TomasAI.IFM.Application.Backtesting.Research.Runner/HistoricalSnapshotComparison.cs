using System.Collections.Immutable;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner;

public enum ResearchComparisonVerdict { ExactMatch,WithinPinnedNumericalTolerance,ExplainedDifference,UnexplainedMismatch,NotQualifiedForScope }
public sealed record ResearchLegacyOpportunity(string OfferId,string SourceSha256,string Mode,DateOnly Session,string Contract,EsDailyStrategyCode Strategy,long DcSourceRow,long SignalSourceRow);
public sealed record ResearchActualOpportunity(string OpportunityKey,string SourceSha256,string Mode,DateOnly Session,string Contract,EsDailyStrategyCode Strategy,long NativeDcOrdinal,long NativeSignalOrdinal,string SnapshotHash);
/// <summary>Explicit source/native mapping evidence. Never inferred from nearest timestamp or changed fills.</summary>
public sealed record ResearchOrdinalMapping(int Version,string SourceSha256,string Mode,DateOnly Session,string Contract,EsDailyStrategyCode Strategy,long LegacyDcRow,long LegacySignalRow,long NativeDcOrdinal,long NativeSignalOrdinal,string MappingEvidenceSha256);
public sealed record ResearchOpportunityMatch(string? LegacyOfferId,string? CanonicalOpportunityKey,string Disposition,string Explanation,string? MappingEvidenceSha256);
public static class HistoricalOpportunityMatcher
{
 public static ImmutableArray<ResearchOpportunityMatch> Match(IReadOnlyList<ResearchLegacyOpportunity> legacy,IReadOnlyList<ResearchActualOpportunity> actual,IReadOnlyList<ResearchOrdinalMapping> mappings)
 {
  bool Hash(string s)=>s is{Length:64}&&s.All(Uri.IsHexDigit);
  bool Scope(string source,string mode,DateOnly day,string contract,EsDailyStrategyCode strategy)=>Hash(source)&&(mode is "Ticks" or "Bars")&&day!=default&&contract is{Length:10}&&contract.StartsWith("ES",StringComparison.Ordinal)&&Enum.IsDefined(strategy);
  if(mappings.Any(m=>m.Version!=1||!Hash(m.MappingEvidenceSha256)||!Scope(m.SourceSha256,m.Mode,m.Session,m.Contract,m.Strategy)||m.LegacyDcRow<=0||m.LegacySignalRow<m.LegacyDcRow||m.NativeDcOrdinal<=0||m.NativeSignalOrdinal<m.NativeDcOrdinal))throw new InvalidDataException("RESEARCH.EXACT_ORDINAL_MAPPING_REQUIRED");
  if(legacy.Any(l=>string.IsNullOrWhiteSpace(l.OfferId)||!Scope(l.SourceSha256,l.Mode,l.Session,l.Contract,l.Strategy)||l.DcSourceRow<=0||l.SignalSourceRow<l.DcSourceRow)||actual.Any(a=>string.IsNullOrWhiteSpace(a.OpportunityKey)||!Hash(a.SnapshotHash)||!Scope(a.SourceSha256,a.Mode,a.Session,a.Contract,a.Strategy)||a.NativeDcOrdinal<=0||a.NativeSignalOrdinal<a.NativeDcOrdinal))throw new InvalidDataException("RESEARCH.OPPORTUNITY_SOURCE_IDENTITY_REQUIRED");
  var results=ImmutableArray.CreateBuilder<ResearchOpportunityMatch>();var used=new HashSet<int>();
  foreach(var old in legacy){
   if(legacy.Count(x=>x.OfferId==old.OfferId&&x.SourceSha256==old.SourceSha256&&x.Mode==old.Mode&&x.Session==old.Session&&x.Contract==old.Contract&&x.Strategy==old.Strategy)!=1){results.Add(new(old.OfferId,null,"AmbiguousLegacyIdentity","Duplicate original OfferId within source/mode scope; no representative was chosen.",null));continue;}
   var map=mappings.Where(m=>m.SourceSha256==old.SourceSha256&&m.Mode==old.Mode&&m.Session==old.Session&&m.Contract==old.Contract&&m.Strategy==old.Strategy&&m.LegacyDcRow==old.DcSourceRow&&m.LegacySignalRow==old.SignalSourceRow).ToArray();
   if(map.Length!=1){results.Add(new(old.OfferId,null,map.Length==0?"MappingUnavailable":"AmbiguousMapping","Exactly one source/native ordinal mapping is required; no timestamp/fill matching was attempted.",null));continue;}
   var proof=map[0];var candidates=actual.Select((x,i)=>(x,i)).Where(p=>p.x.SourceSha256==old.SourceSha256&&p.x.Mode==old.Mode&&p.x.Session==old.Session&&p.x.Contract==old.Contract&&p.x.Strategy==old.Strategy&&p.x.NativeDcOrdinal==proof.NativeDcOrdinal&&p.x.NativeSignalOrdinal==proof.NativeSignalOrdinal).ToArray();
   if(candidates.Length!=1||actual.Count(x=>candidates.Any(c=>c.x.OpportunityKey==x.OpportunityKey))!=1){results.Add(new(old.OfferId,null,candidates.Length==0?"UnmatchedLegacyOpportunity":"AmbiguousActualIdentity","No unique canonical opportunity with the exact declared source identity/ordinals.",proof.MappingEvidenceSha256));continue;}
   var chosen=candidates[0];
   var competitors=legacy.Count(l=>l.SourceSha256==old.SourceSha256&&l.Mode==old.Mode&&l.Session==old.Session&&l.Contract==old.Contract&&l.Strategy==old.Strategy&&mappings.Count(m=>m.SourceSha256==l.SourceSha256&&m.Mode==l.Mode&&m.Session==l.Session&&m.Contract==l.Contract&&m.Strategy==l.Strategy&&m.LegacyDcRow==l.DcSourceRow&&m.LegacySignalRow==l.SignalSourceRow&&m.NativeDcOrdinal==proof.NativeDcOrdinal&&m.NativeSignalOrdinal==proof.NativeSignalOrdinal)==1);
   if(competitors!=1){results.Add(new(old.OfferId,chosen.x.OpportunityKey,"AmbiguousManyToOne","Multiple original opportunities map to this canonical identity; none was selected.",proof.MappingEvidenceSha256));continue;}
   if(!used.Add(chosen.i)){results.Add(new(old.OfferId,chosen.x.OpportunityKey,"AmbiguousManyToOne","A canonical opportunity cannot satisfy two legacy opportunities.",proof.MappingEvidenceSha256));continue;}
   results.Add(new(old.OfferId,chosen.x.OpportunityKey,"ExactIdentityMapping","Identity correspondence only; operator/instruction/execution/accounting parity remains independently judged.",proof.MappingEvidenceSha256));
  }
  for(var i=0;i<actual.Count;i++)if(!used.Contains(i))results.Add(new(null,actual[i].OpportunityKey,"UnmatchedActualOpportunity","No unique legacy opportunity consumed this actual canonical identity.",null));
  return results.ToImmutable();
 }
}
public enum ResearchComparisonScope { PreservedSourceFields,DeclaredModelPipeline,ObservedMarketAndFinancial }
public sealed record ResearchComparisonQualification(ResearchComparisonScope Scope,bool SourcesComplete,bool ModeledSourceUsed,string? QualificationReceiptSha256)
{
 public bool IsQualified=>SourcesComplete&&QualificationReceiptSha256 is{Length:64}&&QualificationReceiptSha256.All(Uri.IsHexDigit)&&!(Scope==ResearchComparisonScope.ObservedMarketAndFinancial&&ModeledSourceUsed);
}
public sealed record ResearchLayerDifference(string Layer,string Field,ResearchComparisonScope Scope,string? Expected,string? Actual,ResearchComparisonVerdict Verdict,string Explanation);
public enum ResearchComparedFieldKind { DiscreteIdentity,SourceOrdinal,SourceTimeNs,TickPrice,Quantity,ExactMoney,NumericalDiagnostic }
public sealed record ResearchPinnedTolerance(int Version,string Field,decimal AbsoluteTolerance,string ProvenanceSha256,string ReviewReference);
/// <summary>Layered scope judgments. Equal PnL never conceals earlier source/decision differences.</summary>
public static class HistoricalLayerComparison
{
 public static ResearchLayerDifference Discrete(string layer,string field,string? expected,string? actual,ResearchComparisonQualification qualification,string? explainedDifferenceReference=null)
 {
  if(!qualification.IsQualified)return new(layer,field,qualification.Scope,expected,actual,ResearchComparisonVerdict.NotQualifiedForScope,"Required observed/model/policy evidence is absent for this comparison scope.");
  if(expected==actual)return new(layer,field,qualification.Scope,expected,actual,ResearchComparisonVerdict.ExactMatch,"Exact discrete value match.");
  return new(layer,field,qualification.Scope,expected,actual,string.IsNullOrWhiteSpace(explainedDifferenceReference)?ResearchComparisonVerdict.UnexplainedMismatch:ResearchComparisonVerdict.ExplainedDifference,string.IsNullOrWhiteSpace(explainedDifferenceReference)?"Discrete source identity/time/tick or decision differs.":"Explicit independently recorded difference: "+explainedDifferenceReference);
 }
 public static ResearchLayerDifference Numerical(string layer,string field,decimal expected,decimal actual,ResearchComparisonQualification qualification,ResearchComparedFieldKind kind,ResearchPinnedTolerance? tolerance=null)
 {
  string Text(decimal v)=>v.ToString(System.Globalization.CultureInfo.InvariantCulture);
  var exact=Discrete(layer,field,Text(expected),Text(actual),qualification);if(exact.Verdict!=ResearchComparisonVerdict.UnexplainedMismatch)return exact;
  if(kind!=ResearchComparedFieldKind.NumericalDiagnostic)return exact;
  if(tolerance is null)return exact;
  if(tolerance.Version!=1||tolerance.Field!=field||tolerance.AbsoluteTolerance<0||tolerance.ProvenanceSha256.Length!=64||!tolerance.ProvenanceSha256.All(Uri.IsHexDigit)||string.IsNullOrWhiteSpace(tolerance.ReviewReference))throw new InvalidDataException("RESEARCH.PINNED_TOLERANCE_INVALID");
  return Math.Abs(expected-actual)<=tolerance.AbsoluteTolerance?exact with{Verdict=ResearchComparisonVerdict.WithinPinnedNumericalTolerance,Explanation="Within the exact independently pinned absolute tolerance: "+tolerance.ReviewReference}:exact;
 }
 public static ResearchComparisonVerdict Overall(IReadOnlyList<ResearchLayerDifference> layers)
 {
  if(layers.Any(l=>l.Verdict==ResearchComparisonVerdict.UnexplainedMismatch))return ResearchComparisonVerdict.UnexplainedMismatch;
  if(layers.Count==0||layers.Select(l=>l.Scope).Distinct().Count()!=1||layers.Any(l=>l.Verdict==ResearchComparisonVerdict.NotQualifiedForScope))return ResearchComparisonVerdict.NotQualifiedForScope;
  if(layers.Any(l=>l.Verdict==ResearchComparisonVerdict.ExplainedDifference))return ResearchComparisonVerdict.ExplainedDifference;
  return layers.Any(l=>l.Verdict==ResearchComparisonVerdict.WithinPinnedNumericalTolerance)?ResearchComparisonVerdict.WithinPinnedNumericalTolerance:ResearchComparisonVerdict.ExactMatch;
 }
}
