using NSubstitute;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Framework.MarketData.DataBento;

namespace TomasAI.IFM.Application.MarketData.UnitTests;

public sealed class DatabentoContractMetadataPublicationTests
{
    [Fact]
    public async Task Initial_reconciliation_and_cold_restart_preserve_exact_committed_provider_metadata_without_rewriting_roles()
    {
        var date = new DateOnly(2026,11,28);
        var es = Definition("ES", "ESZ6", new(2026,12,18), "GLBX.MDP3", 50m);
        var vx = new[] { Definition("VX", "VX/Z6", new(2026,12,16), "XCBF.PITCH", 1000m),
            Definition("VX", "VX/F7", new(2027,1,20), "XCBF.PITCH", 1000m) };
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        catalog.GetFuturesContractsBySymbolAsync("ES",Arg.Any<CancellationToken>()).Returns(_ => new[] {es});
        catalog.GetFuturesContractsBySymbolAsync("VX",Arg.Any<CancellationToken>()).Returns(vx);
        var store = new InMemoryMarketDataServiceStore();
        var registry = Registry();
        using (var first = new DatabentoContractAuthority(store,catalog,registry,TimeProvider.System))
            await first.ReconcileAsync(date,"initial",default);
        Assert.True(registry.TryGetOnTheRunFuturesContract("ES",out var published));
        Assert.Equal(es with { OnTheRun=true,Rollover=true },published);
        Assert.True(registry.TryGetFuturesTermStructureContracts("VX",out var pair));
        Assert.Equal(vx[0] with { OnTheRun=true,Rollover=true },pair.Front);
        Assert.Equal(vx[1] with { OnTheRun=false,Rollover=true },pair.Back);
        var roles = (await store.ListAssignmentsAsync()).ToArray();

        // A metadata revision does not change a contract's already committed role.
        es = es with { DefinitionDigest=new('b',64),EvidenceId="revised-provider-evidence" };
        var restartedRegistry = Registry();
        using var restarted = new DatabentoContractAuthority(store,catalog,restartedRegistry,TimeProvider.System);
        await restarted.ReconcileAsync(date,"restart",default);
        Assert.True(restartedRegistry.TryGetOnTheRunFuturesContract("ES",out published));
        Assert.Equal(es with { OnTheRun=true,Rollover=true },published);
        Assert.Equal(roles,await store.ListAssignmentsAsync());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("different-identity")]
    [InlineData("unproven-alias")]
    [InlineData("duplicate")]
    public async Task Reused_role_cannot_borrow_metadata_from_an_unproven_source(string invalid)
    {
        var date = new DateOnly(2026,11,28);
        var es = Definition("ES","ESZ6",new(2026,12,18),"GLBX.MDP3",50);
        var catalog = Substitute.For<ICurrentFuturesContractCatalog>();
        FuturesContractV3ReadModel[] esRows = [es];
        catalog.GetFuturesContractsBySymbolAsync("ES",Arg.Any<CancellationToken>()).Returns(_ => esRows);
        catalog.GetFuturesContractsBySymbolAsync("VX",Arg.Any<CancellationToken>()).Returns([
            Definition("VX","VX/Z6",new(2026,12,16),"XCBF.PITCH",1000),
            Definition("VX","VX/F7",new(2027,1,20),"XCBF.PITCH",1000)]);
        var store = new InMemoryMarketDataServiceStore();
        var registry = Registry();
        using var authority = new DatabentoContractAuthority(store,catalog,registry,TimeProvider.System);
        await authority.ReconcileAsync(date,"initial",default);
        esRows = invalid switch {
            "missing" => [], "different-identity" => [es with { ContractId="ES20270319" }],
            "unproven-alias" => [es with { LocalSymbol="WRONG" }], _ => [es,es] };
        await authority.ReconcileAsync(date,"restart",default);
        Assert.True(registry.TryGetOnTheRunFuturesContract("ES",out var published));
        Assert.Equal(es.ContractId,published.ContractId);
        Assert.Equal(0,published.SchemaVersion);
        Assert.Null(published.DefinitionDigest);
        Assert.Null(published.TickSize);
    }

    [Theory]
    [InlineData("ES")]
    [InlineData("VX")]
    public async Task Restart_repairs_stale_role_multiplier_from_the_exact_committed_source_before_publishing_qualified_metadata(string root)
    {
        var date = new DateOnly(2026,11,28);
        var es = Definition("ES","ESZ6",new(2026,12,18),"GLBX.MDP3",50);
        var front = Definition("VX","VX/Z6",new(2026,12,16),"XCBF.PITCH",1000);
        var back = Definition("VX","VX/F7",new(2027,1,20),"XCBF.PITCH",1000);
        var expected = root == "ES" ? es : front;
        if(root == "ES") es=es with { Multiplier="1",MultiplierValue=1,SchemaVersion=0 };
        else front=front with { Multiplier="1",MultiplierValue=1,SchemaVersion=0 };
        var catalog=Substitute.For<ICurrentFuturesContractCatalog>();
        catalog.GetFuturesContractsBySymbolAsync("ES",Arg.Any<CancellationToken>()).Returns(_=>new[]{es});
        catalog.GetFuturesContractsBySymbolAsync("VX",Arg.Any<CancellationToken>()).Returns(_=>new[]{front,back});
        var store=new InMemoryMarketDataServiceStore();
        using(var initial=new DatabentoContractAuthority(store,catalog,Registry(),TimeProvider.System))
            await initial.ReconcileAsync(date,"initial",default);
        if(root == "ES") es=expected; else front=expected;
        var registry=Registry();
        using var restarted=new DatabentoContractAuthority(store,catalog,registry,TimeProvider.System);
        var repaired=await restarted.ReconcileAsync(date,"repair",default);
        var role=repaired.Single(value=>value.ContractId==expected.ContractId);
        Assert.Equal(expected.Multiplier,role.Multiplier);
        Assert.Equal(DatabentoContractAuthority.Hash(expected),role.SourceContractHash);
        Assert.Equal(2,role.RowVersion);
        Assert.True(registry.TryGetOnTheRunFuturesContract(root,out var published));
        Assert.Equal(expected with { OnTheRun=true,Rollover=true },published);
        var again=await restarted.ReconcileAsync(date,"repeat",default);
        Assert.Equal(repaired,again);
    }

    static DatabentoContractRegistrationRegistry Registry() => new([],new DatabentoMarketDataRuntimeOptions {
        FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.SyntheticCi,"GLBX.MDP3"),Contracts=[] });

    static FuturesContractV3ReadModel Definition(string root,string raw,DateOnly expiry,string dataset,decimal multiplier) =>
        new($"{root}{expiry:yyyyMMdd}",raw,root,raw,"FUT","USD","CME",multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture),expiry,false,false) {
            SchemaVersion=1,ReviewState=ReferenceReviewState.Reviewed,Dataset=dataset,PublisherId=1,InstrumentId=10252,
            RawSymbol=raw,DefinitionTimestampUtc=new(2026,11,22,12,0,0,TimeSpan.Zero),DefinitionDigest=new('a',64),
            RawDefinitionReference="original-provider-record",ExpirationUtc=new(expiry.ToDateTime(new TimeOnly(14,30),DateTimeKind.Utc)),
            LastTradingUtc=new(expiry.ToDateTime(new TimeOnly(14,30),DateTimeKind.Utc)),MultiplierValue=multiplier,TickSize=.25m,
            MappingVersion="DatabentoFutureDefinition/v1",EvidenceId="original-provider-evidence" };
}
