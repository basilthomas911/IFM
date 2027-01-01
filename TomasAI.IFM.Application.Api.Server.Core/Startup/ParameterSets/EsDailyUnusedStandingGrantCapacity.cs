using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Matches unused standing authority's actual envelope, without removing its legitimate hold.</summary>
public static class EsDailyUnusedStandingGrantCapacity
{
 public static bool Matches(EsDailyExecutionGrant grant,FinancialCapacityUsage actual)
 {
  var expected=grant.Envelope.Exposures.GroupBy(x=>(x.ScopeKind,x.ScopeKey,x.Measure,x.Unit)).ToDictionary(g=>g.Key,g=>g.Sum(x=>decimal.Round(decimal.Abs(x.Amount),10,MidpointRounding.AwayFromZero)));
  if(actual.Scopes.GroupBy(x=>(x.ScopeKind,x.ScopeKey,x.Measure,x.Unit)).Any(g=>g.Count()!=1))return false;
  foreach(var row in actual.Scopes){var key=(row.ScopeKind,row.ScopeKey,row.Measure,row.Unit);if(row.Working!=0||row.Position!=0||row.Held!=expected.GetValueOrDefault(key))return false;expected.Remove(key);}
  if(expected.Values.Any(v=>v!=0))return false;
  var reserved=actual.Scopes.Where(x=>x.ScopeKind==CapacityScopeKind.Fund&&x.ScopeKey==FinancialScopeKeys.Fund(grant.FundId)&&x.Unit==CapacityUnit.Usd&&x.Measure==CapacityMeasure.LossCharge).Sum(x=>x.Held);
  return actual.ReservedFundLossCapital==reserved;
 }
}
