using IFM.Qualification.EsDailyLiveSource;
using Xunit;

public sealed class LiveObservationBudgetTests
{
 [Theory][InlineData(70000,120000)][InlineData(69999,119999)][InlineData(45000,95000)]
 public void Explicit_observation_fits_unchanged_total_bound_and_reserved_margin(int observe,int deadline)
 {
  using var input=new Input();input.Request(observe,deadline).Validate();
 }
 [Theory][InlineData(71000,120000)][InlineData(70000,119999)][InlineData(70000,120001)]
 public void Longer_observation_cannot_exceed_70_seconds_total_120_or_reserved_margin(int observe,int deadline)
 {
  using var input=new Input();Assert.Throws<InvalidDataException>(()=>input.Request(observe,deadline).Validate());
 }
 [Fact]public void Ordinary_default_remains_45_seconds_with_120_second_total()
 {
  using var input=new Input();var request=new LiveSourceRequest(input.Manifest,new string('0',64),input.Output);
  Assert.Equal(45000,request.ObserveMilliseconds);Assert.Equal(120000,request.DeadlineMilliseconds);request.Validate();
 }
 sealed class Input:IDisposable
 {
  readonly string folder=Path.Combine(Path.GetTempPath(),"IFM.IN04.UnitOnly.Budget."+Guid.NewGuid().ToString("N"));
  public string Manifest{get;}public string Output{get;}
  public Input(){Directory.CreateDirectory(folder);Manifest=Path.Combine(folder,"unit-only.mpk");Output=Path.Combine(folder,"fresh-output");File.WriteAllBytes(Manifest,[0]);}
  public LiveSourceRequest Request(int observe,int deadline)=>new(Manifest,new string('0',64),Output,observe,deadline);
  public void Dispose(){File.Delete(Manifest);Directory.Delete(folder);}
 }
}
