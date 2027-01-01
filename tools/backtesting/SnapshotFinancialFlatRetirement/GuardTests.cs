using System.Diagnostics;
using System.Text.Json;
using Xunit;
public class GuardTests{
 static JsonElement Facts(string changed="",long value=0)=>JsonSerializer.SerializeToElement(new Dictionary<string,long>{{"workingOrPosition",0},{"reservations",0},{"orders",0},{"executions",0},{"fills",0},{"closingClaims",0},{"activeExecutions",0},{"intents",0},{"accepted",0},{"handoffs",0},{"pending",1}}.ToDictionary(p=>p.Key,p=>p.Key==changed?value:p.Value));
 [Fact]public void Original_unused_startup_grant_is_allowed()=>Rules.RequireNoDispatch(Facts());
 [Theory][InlineData("workingOrPosition")][InlineData("reservations")][InlineData("orders")][InlineData("executions")][InlineData("fills")][InlineData("closingClaims")][InlineData("activeExecutions")][InlineData("intents")][InlineData("accepted")][InlineData("handoffs")]
 public void Any_material_or_pending_dispatch_blocks_retirement(string name)=>Assert.Throws<InvalidDataException>(()=>Rules.RequireNoDispatch(Facts(name,1)));
 [Theory][InlineData(0)][InlineData(2)]public void Exactly_one_original_startup_grant_is_required(int pending)=>Assert.Throws<InvalidDataException>(()=>Rules.RequireNoDispatch(Facts("pending",pending)));
 [Fact]public void Live_exact_original_process_is_not_physically_excluded(){using var p=Process.GetCurrentProcess();Assert.False(Rules.OriginalExcluded(new(p.Id,p.StartTime.ToUniversalTime().Ticks,p.MainModule!.FileName!,new('a',64))));}
 [Fact]public void Original_process_start_identity_prevents_PID_reuse_confusion(){using var p=Process.GetCurrentProcess();Assert.True(Rules.OriginalExcluded(new(p.Id,p.StartTime.ToUniversalTime().Ticks-1,p.MainModule!.FileName!,new('a',64))));}
 static JsonElement Ledger(string changed="",bool occupied=false)=>JsonSerializer.SerializeToElement(new Dictionary<string,object>{{"AccountAlias","Test"},{"IsolationScope","backtesting/11111111111111111111111111111111/1"},{"Orders",changed=="Orders"&&occupied?new[]{1}:Array.Empty<int>()},{"Operations",changed=="Operations"&&occupied?new[]{1}:Array.Empty<int>()},{"Positions",changed=="Positions"&&occupied?new[]{1}:Array.Empty<int>()},{"Observations",changed=="Observations"&&occupied?new[]{1}:Array.Empty<int>()},{"QuoteReceipts",Array.Empty<int>()},{"MatchReceipts",Array.Empty<int>()},{"Quarantines",Array.Empty<int>()}});
 [Fact]public void Exact_unused_ledger_is_allowed()=>Rules.RequireEmptyLedger(Ledger(),"Test",Guid.Parse("11111111-1111-1111-1111-111111111111"),1);
 [Theory][InlineData("Orders")][InlineData("Operations")][InlineData("Positions")][InlineData("Observations")]
 public void Any_broker_material_record_blocks(string name)=>Assert.Throws<InvalidDataException>(()=>Rules.RequireEmptyLedger(Ledger(name,true),"Test",Guid.Parse("11111111-1111-1111-1111-111111111111"),1));
 [Fact]public void Wrong_run_cannot_retire_ledger()=>Assert.Throws<InvalidDataException>(()=>Rules.RequireEmptyLedger(Ledger(),"Test",Guid.NewGuid(),1));
 [Fact]public void Durable_grant_uses_normal_financial_string_enum_codec_and_packet_roundtrips(){
  using var data=JsonDocument.Parse("""{"Limits":[{"Unit":"Usd","Measure":"Margin","ScopeKind":"Fund","ScopeKey":"701","Amount":25000}]}""");
  var grant=Rules.ReadStoredGrant(data.RootElement);Assert.Equal("Usd",grant.Limits[0].Unit.ToString());
  var wire=JsonSerializer.Serialize(grant);var restored=JsonSerializer.Deserialize<TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionGrant>(wire)!;Assert.Equal(grant.Limits[0].Unit,restored.Limits[0].Unit);
 }
}
