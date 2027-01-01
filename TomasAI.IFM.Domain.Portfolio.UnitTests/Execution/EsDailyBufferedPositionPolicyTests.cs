using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
namespace TomasAI.IFM.Domain.Portfolio.UnitTests.Execution;
public sealed class EsDailyBufferedPositionPolicyTests
{
 static readonly DateTime Now=new(2026,12,27,15,0,0,DateTimeKind.Utc);
 [Theory][InlineData(2026,1,15,false,20)][InlineData(2026,7,15,false,19)][InlineData(2026,11,27,true,17)]
 public void FlatByUsesEasternTimeAndPublishedShortenedSession(int year,int month,int day,bool shortened,int utcHour)
 {
  Assert.Equal(new DateTime(year,month,day,utcHour,45,0,DateTimeKind.Utc),EsDailyQuantityModel.FlatByUtc(new(year,month,day),shortened));
 }
 [Fact] public void WarningLatchesNextObservationAndReboundCannotCancelOrAddBack()
 {
  var p=new EsDailyBufferedPositionPolicy(new());var flat=Now.AddHours(1);
  Assert.Equal(0,p.Observe(47000,3,false,1,Now,flat));Assert.Equal(2,p.PlannedRetained);
  Assert.Equal(1,p.Observe(60000,3,false,2,Now,flat));Assert.Equal(0,p.Observe(30000,3,true,3,Now,flat));Assert.Equal(2,p.Observe(60000,3,false,4,Now,flat));
  Assert.Equal(0,p.Observe(60000,1,false,5,Now,flat));Assert.Null(p.PlannedRetained);
 }
 [Fact] public void FlatClearsPositionLatchAndCreatesNoLossDayLock()
 {
  var p=new EsDailyBufferedPositionPolicy(new());var flat=Now.AddHours(1);
  Assert.Equal(0,p.Observe(0,3,false,1,Now,flat));Assert.Equal(3,p.Observe(0,3,false,2,Now,flat));
  Assert.Equal(0,p.Observe(0,0,false,3,Now,flat));Assert.Equal(0,p.Observe(50000,3,false,4,Now,flat));Assert.Null(p.PlannedRetained);
 }
 [Fact] public void SessionFlattenReleaseRequiresAllContractsAndCoalescesPendingClose()
 {
  var p=new EsDailyBufferedPositionPolicy(new());var flat=Now.AddSeconds(2);
  Assert.Equal(0,p.Observe(250000,15,false,1,Now,flat));Assert.Equal(0,p.Observe(250000,15,true,2,Now.AddSeconds(1),flat));
  Assert.Equal(15,p.Observe(250000,15,false,3,flat,flat));
 }
}
