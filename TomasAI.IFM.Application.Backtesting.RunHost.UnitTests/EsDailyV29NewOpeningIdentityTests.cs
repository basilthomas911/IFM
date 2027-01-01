using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;
public sealed class EsDailyV29NewOpeningIdentityTests
{
 [Fact]
 public void New_opening_from_confirmed_Flat_does_not_reuse_the_previous_resolved_trade_ids()
 {
  var prior=new EsDailyWaveFinancialInput{Account="Pure",PortfolioId=1,FundId=2,Contract="ES20261218",PositionState=EsDailyWavePositionState.Flat,
   SignedQuantity=0,FinancialRevision=7,ObservedNs=100,PositionId="PriorClosedTrade",OpeningOperationId=Guid.NewGuid(),ClosingOperationId=Guid.NewGuid(),AdjustmentOperationId=Guid.NewGuid()};
  var owner=new EsDailyWavePositionOwner();owner.InitializeFreshNormal(prior);var group=Guid.NewGuid();
  Assert.True(owner.TryReserveOpening(group,101));var pending=owner.Read();
  Assert.Equal(group,pending.HandoffGroupId);Assert.Null(pending.PositionId);Assert.Null(pending.OpeningOperationId);
  Assert.Null(pending.ClosingOperationId);Assert.Null(pending.AdjustmentOperationId);
  Assert.Equal(7,pending.FinancialRevision);Assert.Equal("Pure",pending.Account);Assert.Equal(0,pending.SignedQuantity);
  Assert.NotNull(prior.ClosingOperationId);Assert.True(owner.TryReleaseUnusedHandoff(group,102));
  Assert.Equal(EsDailyWavePositionState.Flat,owner.Read().PositionState);
 }
}
