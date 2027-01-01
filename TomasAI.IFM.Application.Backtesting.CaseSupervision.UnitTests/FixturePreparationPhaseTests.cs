using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
public sealed class FixturePreparationPhaseTests
{
 static SupervisionProfile Profile(){var b=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"resources.json"));return SupervisionProfile.Read(b,Convert.ToHexStringLower(SHA256.HashData(b)));}
 static AttemptSupervisor Owner(ManualPhysicalTime time)=>new(Profile(),AttemptBudgetIdentity.Create(Guid.NewGuid(),new('a',64),time.GetUtcNow(),Profile(),time),_=>{},time);
 [Fact]public void Pinned_fixture600_boundary_and_reentry_preserve_original_timestamp_and_harddeadline()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var deadline=owner.Identity.HardDeadlineUtc;owner.EnterFixturePreparationPhase();
  for(var i=1;i<=5;i++){time.Advance(TimeSpan.FromSeconds(100));owner.ObserveProgress("GenuineCompletedFixtureWork",i);}owner.EnterFixturePreparationPhase();time.Advance(TimeSpan.FromSeconds(99));Assert.Null(owner.Snapshot().Failure);time.Advance(TimeSpan.FromSeconds(1));Assert.Equal("SUPERVISION.PHASE_TIMEOUT",owner.Snapshot().Failure!.Code);Assert.Equal(deadline,owner.Identity.HardDeadlineUtc);
 }
 [Fact]public void Ordinary300_remains_and_generic_phase_cannot_select_fixture_allowance()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);Assert.Throws<SupervisionException>(()=>owner.EnterPhase(AttemptSupervisor.FixturePreparationPhase));owner.EnterPhase("OrdinaryPreparation");
  time.Advance(TimeSpan.FromSeconds(100));owner.ObserveProgress("Genuine",1);time.Advance(TimeSpan.FromSeconds(100));owner.ObserveProgress("Genuine",2);time.Advance(TimeSpan.FromSeconds(100));Assert.Equal("SUPERVISION.PHASE_TIMEOUT",owner.Snapshot().Failure!.Code);
 }
 [Fact]public void Fixture_phase_still_enforces180_idle_and_duplicates_cannot_refresh()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);owner.EnterFixturePreparationPhase();owner.ObserveProgress("ActualAck",1);time.Advance(TimeSpan.FromSeconds(179));Assert.False(owner.ObserveProgress("ActualAck",1));time.Advance(TimeSpan.FromSeconds(1));Assert.Equal("SUPERVISION.NO_PROGRESS_TIMEOUT",owner.Snapshot().Failure!.Code);
 }
 [Fact]public void Fixture_transition_does_not_extend_original_total_or_cleanup_reserve()
 {
  var time=new ManualPhysicalTime();using var owner=Owner(time);var deadline=owner.Identity.HardDeadlineUtc;
  for(var i=1;i<=17;i++){owner.EnterPhase("LegitimatePhase"+i);time.Advance(TimeSpan.FromSeconds(100));owner.ObserveProgress("CompletedOwnedWork",i);}owner.EnterFixturePreparationPhase();time.Advance(TimeSpan.FromSeconds(40));Assert.Equal("SUPERVISION.OVERALL_TIMEOUT_CLEANUP_RESERVED",owner.Snapshot().Failure!.Code);Assert.Equal(deadline,owner.Identity.HardDeadlineUtc);
 }
}
