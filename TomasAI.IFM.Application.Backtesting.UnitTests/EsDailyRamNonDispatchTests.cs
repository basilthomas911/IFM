using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
namespace TomasAI.IFM.Application.Backtesting.UnitTests;
public sealed class EsDailyRamNonDispatchTests
{
 static EsDailyRamSource Source(){var run=Guid.NewGuid();return new(new(EsDailyRamSourceKind.PreparedHistorical,run,Guid.NewGuid(),new(run,new(2026,12,4),"ES20261218","prepared-test")),8);}
 [Theory][InlineData("Rejected")][InlineData("Refused")][InlineData("BusyDropped")]
 public void DefinitiveNormalNonDispatchReleasesOnlyItsUnusedRetention(string outcome)
 {
  var s=Source();var first=Guid.NewGuid();var intent=Guid.NewGuid();s.ArmOpening(first);s.BindBrokerOperation(first,intent);
  Assert.True(s.TryReleaseDefinitiveNonDispatch(first,new(Guid.NewGuid(),intent,outcome,"KnownNoEffect")));
  Assert.Equal(0,s.OpeningCount);var next=Guid.NewGuid();s.ArmOpening(next);Assert.Equal(next,s.GetOpeningState(next).OperationId);
 }
 [Theory][InlineData("Unresolved")][InlineData("Accepted")]
 public void UnknownOrAcceptedOutcomeKeepsOriginalOwner(string outcome)
 {
  var s=Source();var id=Guid.NewGuid();s.ArmOpening(id);
  Assert.False(s.TryReleaseDefinitiveNonDispatch(id,new(Guid.NewGuid(),Guid.Empty,outcome,"Retained")));
  Assert.Equal(1,s.OpeningCount);Assert.Equal(id,s.GetOpeningState(id).OperationId);
 }
 [Fact] public void ActualExecutionCannotBeReleasedAsANonDispatch()
 {
  var s=Source();s.Publish(new(s.Identity,1,new(s.Identity.SourceEpoch,"ES20261218",new(2026,12,4),1,100,100,1),100));
  var id=Guid.NewGuid();s.ArmOpening(id);s.RecordExecutionCut(id,Guid.NewGuid(),1,100,2);
  Assert.False(s.TryReleaseDefinitiveNonDispatch(id,new(Guid.NewGuid(),Guid.Empty,"Refused","ContradictingReceipt")));
  Assert.Equal(1,s.OpeningCount);
 }
}
