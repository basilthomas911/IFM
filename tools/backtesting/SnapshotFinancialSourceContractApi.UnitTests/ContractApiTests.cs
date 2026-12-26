using Ifm.SnapshotFinancialSourceContractApi;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public class ContractApiTests
{
 static FuturesContractV3ReadModel Definition()=>new(){ContractId="ES20261218",Symbol="ES",Dataset="GLBX.MDP3",Currency="USD",Multiplier="50",MultiplierValue=50,TickSize=.25m,SchemaVersion=1,EvidenceId="SyntheticControlled.MetadataOnly",LastTradeDate=new(2026,12,18)};
 static SnapshotFinancialClock Clock(){EsDailyNumber N(string s,string u)=>new(EsDailyNumericType.Int64,u,"Controlled",s);return new(new("Identity","1","Original.UTC","Scenario.UTC","Physical.Monotonic",N("0","ns"),N("0","ns"),N("1","ratio"),N("1","ratio")),Guid.NewGuid(),Guid.NewGuid(),new(4,16),_=>ValueTask.CompletedTask,1000);}
 [Fact]public async Task Actual_typed_Rust_facade_exposes_only_the_supplied_ES_contract_and_explicit_optional_VX_absence()
 {
  await using var clock=Clock();var definition=Definition();await using var source=new FinancialSourceContractApi(definition,clock);Assert.True(source.Api.TryGetOnTheRunFuturesContract("ES",out var observed));Assert.Equal(definition,observed);Assert.False(source.Api.TryGetOnTheRunFuturesContract("VX",out var absent));Assert.Null(absent);Assert.False(source.Api.TryGetOnTheRunFuturesContract("NQ",out _));Assert.Equal(1000,clock.GetTimestamp());
 }
 [Fact]public async Task Price_and_history_requests_cannot_turn_metadata_into_market_readiness()
 {
  await using var clock=Clock();await using var source=new FinancialSourceContractApi(Definition(),clock);Assert.Throws<ReplayNoCoverageException>(()=>source.Api.TryGetLastTickPrice("ES20261218",out _));await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>source.Api.GetFuturesContractAsync("ES20261218"));Assert.Equal(1000,clock.GetTimestamp());
 }
 [Fact]public async Task Starting_an_undeclared_market_backend_fails_instead_of_creating_fake_coverage()
 {await using var clock=Clock();await using var source=new FinancialSourceContractApi(Definition(),clock);await Assert.ThrowsAsync<ReplayNoCoverageException>(()=>source.Api.StartAsync(new(2026,11,4)));}
 [Fact]public async Task Invalid_native_contract_economics_are_not_replaced_by_defaults()
 {await using var clock=Clock();Assert.Throws<InvalidDataException>(()=>new FinancialSourceContractApi(Definition() with{TickSize=.5m},clock));}
 [Fact]public async Task Disposed_metadata_port_cannot_be_reused_as_a_native_or_financial_owner()
 {await using var clock=Clock();var source=new FinancialSourceContractApi(Definition(),clock);await source.DisposeAsync();Assert.Throws<ObjectDisposedException>(()=>source.Api.TryGetOnTheRunFuturesContract("ES",out _));Assert.Equal(1000,clock.GetTimestamp());}
}
