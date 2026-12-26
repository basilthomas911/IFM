using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed partial class BacktestingPreparedEditorTests
{
 [Fact] public async Task First_create_can_narrow_then_restore_actual_qualified_bounds_and_preview_rejects_outside()
 {
  var (original,payload)=Fixture();var full=original.Definition with{ProfileId=Guid.NewGuid(),Revision=1};var setting=full.Strategies[0];
  var narrow=full with{Strategies=full.Strategies.SetItem(0,setting with{Window=setting.Window with{StartInclusive=setting.Window.StartInclusive.AddMinutes(1)}})};
  var store=new Store();await using var resident=new BacktestingResidentSession(TimeProvider.System);var source=new CountingPreparer(payload);var coordinator=new BacktestingPreparedConfigurationCoordinator(store,resident,[source]);
  await coordinator.ApplyAsync(new(Guid.NewGuid(),0,narrow,payload.SessionDate,["MorningBull"],"fixture"),true,default);
  var catalog=await coordinator.EditorAsync(default);Assert.Equal(setting.Window.StartInclusive.ToString("HH:mm:ss"),catalog.Fields.Single(x=>x.Strategy==setting.Strategy&&x.Name=="Strategies.Window.StartInclusive").Minimum);
  var restored=full with{Revision=2};var impact=await coordinator.ImpactAsync(new(Guid.NewGuid(),1,restored,payload.SessionDate,["MorningBull"]),default);Assert.True(impact.CanApply);Assert.False(impact.RequiresPreparation);var applied=await coordinator.ApplyAsync(new(Guid.NewGuid(),1,restored,payload.SessionDate,["MorningBull"]),false,default);Assert.Equal(0,applied.PreparedSessions);Assert.Equal(1,source.Calls);
  var outside=restored with{Revision=3,Strategies=restored.Strategies.SetItem(0,setting with{Window=setting.Window with{StartInclusive=setting.Window.StartInclusive.AddMinutes(-1)}})};
  var rejected=await coordinator.ImpactAsync(new(Guid.NewGuid(),2,outside,payload.SessionDate,["MorningBull"]),default);Assert.False(rejected.CanApply);Assert.False(rejected.RequiresPreparation);Assert.Equal("BACKTEST.PREPARED.WINDOW_OUTSIDE_PREPARED_COVERAGE",rejected.Reason);Assert.Equal(2,store.Current!.SelectionVersion);Assert.Equal(1,source.Calls);
 }
}
