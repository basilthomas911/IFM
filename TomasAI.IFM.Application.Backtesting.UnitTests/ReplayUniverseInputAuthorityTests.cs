using NSubstitute;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Replay;

namespace TomasAI.IFM.Application.Backtesting.UnitTests;

public sealed class ReplayUniverseInputAuthorityTests
{
    static readonly DateTimeOffset Cut=DateTimeOffset.Parse("2026-11-04T14:30:00Z");
    static ReplayUniverseInputContract Input(string contract,string dataset,MarketDataLane lane,uint source,DateTimeOffset from,DateTimeOffset to)
        =>new(new(contract,42,1,lane),Substitute.For<IReplayMarketArchiveDecoder>(),dataset,
            [new("source-"+source,source,"not-opened-during-admission.dbn",1,new string('0',64),from,to)]);
    [Fact]
    public void A_split_contract_cannot_hide_a_gap_between_individually_valid_archive_sets()
    {
        var first=Input("ES20261218","GLBX.MDP3",MarketDataLane.FuturesGlbx,1,Cut,Cut.AddMinutes(1));
        var later=Input("ES20261218","GLBX.MDP3",MarketDataLane.FuturesGlbx,2,Cut.AddMinutes(2),Cut.AddMinutes(3));
        Assert.Throws<InvalidDataException>(()=>new ReplayUniverseInputSource([first,later]));
    }
    [Theory]
    [InlineData("GLBX.MDP3",MarketDataLane.FuturesXcbf)]
    [InlineData("XCBF.PITCH",MarketDataLane.FuturesGlbx)]
    [InlineData("GLBX.MDP3",MarketDataLane.OptionsGlbx)]
    public void Source_dataset_cannot_relabel_another_lane(string dataset,MarketDataLane lane)
        =>Assert.Throws<InvalidDataException>(()=>new ReplayUniverseInputSource([Input("ES20261218",dataset,lane,1,Cut,Cut.AddMinutes(1))]));
    [Fact]
    public void ES_and_two_VX_contracts_can_reuse_provider_instrument_numbers_on_distinct_sources()
    {
        var source=new ReplayUniverseInputSource([
            Input("ES20261218","GLBX.MDP3",MarketDataLane.FuturesGlbx,1,Cut,Cut.AddMinutes(1)),
            Input("VX20261118","XCBF.PITCH",MarketDataLane.FuturesXcbf,2,Cut,Cut.AddMinutes(1)),
            Input("VX20261216","XCBF.PITCH",MarketDataLane.FuturesXcbf,3,Cut,Cut.AddMinutes(1))]);
        Assert.Equal(3,source.ContractsBySource.Count);
    }
}
