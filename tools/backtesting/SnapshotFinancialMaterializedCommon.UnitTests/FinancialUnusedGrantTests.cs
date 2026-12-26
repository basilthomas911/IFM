using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
public sealed class FinancialUnusedGrantTests
{
 static (EsDailyExecutionGrant Grant,FinancialCapacityUsage Usage) Data(){var key=FinancialScopeKeys.Fund(2);var g=new EsDailyExecutionGrant{FundId=2,Envelope=new(){Exposures=[new(){ScopeKind=CapacityScopeKind.Fund,ScopeKey=key,Measure=CapacityMeasure.LossCharge,Unit=CapacityUnit.Usd,Amount=2500m}]}};return(g,new([new(CapacityScopeKind.Fund,key,CapacityMeasure.LossCharge,CapacityUnit.Usd,2500m,0,0)]){ReservedFundLossCapital=2500m});}
 [Fact]public void Actual_unused_grant_hold_matches_its_committed_envelope(){var(g,u)=Data();Assert.True(FinancialUnusedGrantCapacity.Matches(g,u));}
 [Theory][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)]public void Unexpected_hold_working_position_duplicate_or_reserved_rejects(int field){var(g,u)=Data();u=field switch{0=>u with{Scopes=[u.Scopes[0] with{Held=2501}]},1=>u with{Scopes=[u.Scopes[0] with{Working=1}]},2=>u with{Scopes=[u.Scopes[0] with{Position=1}]},3=>u with{Scopes=[u.Scopes[0],u.Scopes[0]]},_=>u with{ReservedFundLossCapital=0}};Assert.False(FinancialUnusedGrantCapacity.Matches(g,u));}
 [Fact]public void Missing_active_grant_hold_rejects(){var(g,u)=Data();Assert.False(FinancialUnusedGrantCapacity.Matches(g,u with{Scopes=[],ReservedFundLossCapital=0}));}
}
