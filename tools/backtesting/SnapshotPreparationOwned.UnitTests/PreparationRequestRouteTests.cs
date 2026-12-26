using Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed class PreparationRequestRouteTests
{
 [Fact]public void All_normal_import_Assigned_and_export_requests_have_actual_selected_handler()
 {var routes=PreparedHistoryRequestRoutes.Inspect(new());Assert.Equal(22,routes.Length);Assert.Contains(routes,r=>r.Request.EndsWith("GetEsDailyHistoryQuery")&&r.ActualOwner.EndsWith("EsDailyStrategyQueryActor"));Assert.Contains(routes,r=>r.Request.EndsWith("GetAssignedEsDailyPublicationBundleQuery")&&r.ActualOwner.EndsWith("ParameterSetQueryActor"));Assert.Contains(routes,r=>r.Request.EndsWith("GetOnTheRunFuturesContractQuery")&&r.ActualOwner.EndsWith("FuturesContractQueryActor"));}
 [Theory][InlineData("EsDailyStrategyQueryActor")][InlineData("ParameterSetQueryActor")][InlineData("StrategyCatalogCommandActor")][InlineData("FuturesContractQueryActor")]
 public void Missing_genuine_readonly_or_metadata_mailbox_rejects_before_any_import(string missing)
 {var owners=new PreparedHistoryActorRegistry().ImplementationTypes.Where(t=>t.Name!=missing).ToArray();var error=Assert.Throws<InvalidDataException>(()=>PreparedHistoryRequestRoutes.Require(owners));Assert.Contains("REQUIRED_REQUEST_ROUTE_UNBOUND",error.Message);}
}
