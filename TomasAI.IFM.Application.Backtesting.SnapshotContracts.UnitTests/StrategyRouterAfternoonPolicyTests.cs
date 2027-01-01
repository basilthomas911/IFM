using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
namespace TomasAI.IFM.Application.Backtesting.SnapshotContracts.UnitTests;
public sealed partial class StrategyRouterTests
{
 [Theory][InlineData("13:29:59.9999999",false)][InlineData("13:30:00",true)][InlineData("14:59:59.9999999",true)][InlineData("15:00:00",true)][InlineData("15:44:59.9999999",true)][InlineData("15:45:00",false)]
 public void Bear_extension_has_continuous_1330_to_1545_entry_window(string time,bool selected)
 {
  var result=EsDailyStrategyRouter.Route(Input(time) with{Bull=Absent(),Bear=Bear()});
  Assert.Equal(selected?EsDailyRouteKind.Selected:EsDailyRouteKind.None,result.Kind);
  Assert.Equal(selected?EsDailyStrategyCode.AfternoonBearExtension:null,result.Strategy);
  if(selected)Assert.Contains("[13:30, 15:45)",result.Description);
 }
 [Theory][InlineData("13:30:00")][InlineData("14:59:59.9999999")]
 public void Both_afternoon_matches_are_explicit_error_with_no_priority(string time)
 {
  var result=EsDailyStrategyRouter.Route(Input(time) with{Bear=Bear()});Assert.Equal("AMBIGUOUS_SELECTION",result.Code);Assert.Equal(EsDailyRouteKind.Error,result.Kind);Assert.Null(result.Strategy);
  Assert.Contains("AfternoonBullFade",result.Description);Assert.Contains("AfternoonBearExtension",result.Description);
 }
 [Theory][InlineData("13:30:00")][InlineData("14:30:00")][InlineData("15:00:00")]
 public void Pending_order_blocks_both_afternoon_windows_before_wave_reads(string time)
 {
  var result=EsDailyStrategyRouter.Route(Input(time) with{Bull=new(),Bear=new(),Financial=Flat() with{State=EsDailyRouterFinancialState.EntryPending,EsPendingOperationCount=1,PendingOperationId=Guid.NewGuid()}});
  Assert.Equal(EsDailyRouteKind.BlockedNoTrade,result.Kind);Assert.Null(result.Strategy);
 }
 [Theory][InlineData(EsDailyStrategyCode.MorningBear,"13:30:00")][InlineData(EsDailyStrategyCode.AfternoonBullFade,"15:00:00")][InlineData(EsDailyStrategyCode.AfternoonBullFade,"15:44:59.9999999")]
 public void Existing_owner_is_not_replaced_by_an_afternoon_entry(EsDailyStrategyCode owner,string time)
 {
  var result=EsDailyStrategyRouter.Route(Input(time) with{Bull=Bull(),Bear=Bear(),Financial=Open(owner)});
  Assert.Equal(owner,result.Strategy);Assert.Equal(EsDailyRoutePurpose.ManageExisting,result.Purpose);
 }
 [Fact] public void Both_afternoon_owners_stop_routing_at_1545()
 {
  foreach(var owner in new[]{EsDailyStrategyCode.AfternoonBullFade,EsDailyStrategyCode.AfternoonBearExtension})Assert.Equal(EsDailyRouteKind.None,EsDailyStrategyRouter.Route(Input("15:45:00") with{Financial=Open(owner),Bull=Bull(),Bear=Bear()}).Kind);
 }
 [Fact] public void Morning_bear_horizon_is_unchanged()
 {
  foreach(var time in new[]{"09:30:00","10:59:59.9999999"})Assert.Equal(EsDailyStrategyCode.MorningBear,EsDailyStrategyRouter.Route(Input(time) with{Bull=Absent(),Bear=Bear()}).Strategy);
  Assert.Equal(EsDailyRouteKind.None,EsDailyStrategyRouter.Route(Input("11:00:00") with{Bull=Absent(),Bear=Bear()}).Kind);
 }
}
