using TomasAI.IFM.Application.Backtesting.CaseData;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

public sealed class ReplayNormalMarketCoverageTests
{
    static HarnessCase Case(string[] contracts)
    {
        var start = DateTimeOffset.Parse("2026-11-04T14:30:00Z");
        return new(1, "coverage", new string('a', 64), start, start.AddHours(1), new(50000,25000,50000,1,.02m,1000),
            new("policy", HarnessEntryEvidence.MorningBull, HarnessPnlSign.Profit, "exit", 1, false), [],
            [new("definitions", HarnessSourceKind.Definitions, "definitions.json", 1, new string('b',64), "definitions.v1", "original.v1",
                contracts, start.AddDays(-1), start.AddDays(1), start)], [], []);
    }
    [Fact]
    public void Authored_vx_metadata_cannot_qualify_an_es_only_concrete_owner()
    {
        var data = Case(["ES20261218", "VX20261118", "VX20261216"]);
        Assert.Throws<ReplayNoCoverageException>(() => ReplayNormalMarketCoverage.Require(data, ["ES20261218"]));
        ReplayNormalMarketCoverage.Require(data, ["ES20261218", "VX20261118", "VX20261216"]);
    }
    [Fact]
    public void Case_cannot_reduce_normal_required_universe_to_its_implemented_owner()
        => Assert.Throws<ReplayNoCoverageException>(() => ReplayNormalMarketCoverage.Require(Case(["ES20261218"]), ["ES20261218"]));

    [Fact]
    public void Matching_contract_labels_cannot_substitute_for_pinned_owner_source_hashes()
    {
        var data=Case(["ES20261218","VX20261118","VX20261216"]);var source=data.Sources[0];
        data=data with {Sources=[source,source with {Id="seed",Kind=HarnessSourceKind.SeedBars},source with {Id="market",Kind=HarnessSourceKind.MarketEvents}]};
        var file=new ReplayLocalFile("controlled-model-only",1,source.Sha256);
        ReplayCompanionFuture Input(string contract,string dataset,uint id)=>new(file,new(dataset,file.Sha256,"prepared",1,file.Sha256),file,
            new(dataset,file.Sha256,"seeds",1,file.Sha256,contract,contract,id,1,data.StartUtc.AddDays(-1),data.StartUtc),
            [new(contract,id,"market",1,file.Sha256,data.StartUtc.AddDays(-1),data.ExclusiveEndUtc)],contract,contract,id,1);
        var es=Input("ES20261218","GLBX.MDP3",1);var vx=Input("VX20261118","XCBF.PITCH",2);var back=Input("VX20261216","XCBF.PITCH",3);
        var dataset=new ReplayEsDataset(2,file,file,es.Definitions,file,es.Warmup,es.MarketArchives,es.Contract,es.ProviderSymbol,1,1,
            new(2026,11,4),data.StartUtc.AddDays(-1),data.StartUtc,data.ExclusiveEndUtc,CompanionFutures:[vx,back]);
        ReplayNormalMarketCoverage.RequireDataset(data,dataset);
        Assert.Throws<ReplayNoCoverageException>(()=>ReplayNormalMarketCoverage.RequireDataset(data,dataset with
            {CompanionFutures=[vx with {OriginalDefinitions=file with {Sha256=new string('c',64)}},back]}));
        Assert.Throws<ReplayNoCoverageException>(()=>ReplayNormalMarketCoverage.RequireDataset(data with {Sources=[source]},dataset));
        Assert.Throws<ReplayNoCoverageException>(()=>ReplayNormalMarketCoverage.RequireDataset(data,dataset with {Version=1}));
    }
}
