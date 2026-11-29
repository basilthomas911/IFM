using MessagePack;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Application.MarketData.Pricing;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Framework.Serialization;
using TomasAI.IFM.TestSupport.ResidentActors;
using DomainPricing = TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition.Pricing;
using Composer = TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;

public sealed class FuturesClockCompositionTests
{
    [Theory]
    [InlineData("LongFuture")]
    [InlineData("ShortFuture")]
    public async Task PostgreSQL_frozen_futures_clock_policy_survives_reload_and_composes_without_restamping(string variant)
    {
        var command=await CompositionFixture.Command(variant);
        var at=new DateTimeOffset(command.EvaluatedAtUtc);
        var market=CompositionSnapshotAdapter.To(command.MarketSnapshot);
        var instrument=Assert.Single(market.Instruments).Instrument;
        var quote=instrument.Quote! with { EventAtUtc=at.AddMilliseconds(1250),ReceivedAtUtc=at };
        instrument=instrument with { Quote=quote };
        var request=new CompositionSnapshotRequest(Guid.NewGuid(),market.ScopeId,market.Horizon,market.GenerationId,at,at.AddSeconds(2),false)
        { MaximumSourceClockLeadMilliseconds=2000 };
        var captured=await new MarketCompositionSnapshotProvider(new Source(new(market.ScopeToken,market.GenerationId,1,[instrument],null)),new Clock(at)).CaptureAsync(request,default);
        Assert.Null(captured.Failure);
        var key=CompositionPreparationAcceptance.Key(command.WorkflowView);
        var preparation=new CompositionPreparation(2,key,"GLBX.MDP3",request,captured.Snapshot!,at,"");
        preparation=preparation with { Digest=PricingSemanticHash.Compute(preparation) };
        CompositionPreparationService.Validate(preparation);
        await using var database=new ResidentPilotDatabase();
        await database.InitializeAsync();
        var stored=await database.Market.CommitAsync(preparation,default);
        Assert.Equal(preparation.Digest,stored.Digest);
        await using var reopened=new ResidentPilotDatabase(database.TestConnectionString);
        await reopened.InitializeAsync();
        var restored=await reopened.Market.ReadAsync(key,default);
        Assert.NotNull(restored);
        CompositionPreparationService.Validate(restored);
        Assert.Equal(preparation.Digest,restored.Digest);
        Assert.Equal(quote,Assert.Single(restored.Snapshot.Instruments).Instrument.Quote);
        Assert.Equal(2000,restored.Request.MaximumSourceClockLeadMilliseconds);
        var domain=CompositionSnapshotAdapter.From(restored.Snapshot);
        Assert.Equal(2000,domain.MaximumSourceClockLeadMilliseconds);
        var replay=MessagePackBinarySerializer.Shared.Deserialize<DomainPricing.MarketCompositionSnapshot>(MessagePackBinarySerializer.Shared.Serialize(domain)!);
        Assert.Equal(domain.Digest,replay!.Digest);
        Assert.Equal(quote.EventAtUtc,Assert.Single(replay.Instruments).Instrument.Quote.EventAtUtc);
        var frozen=CompositionFixture.Seal(command with { MarketSnapshot=replay });
        var result=new Composer(new Black76ComposerPricer()).Calculate(frozen);
        Assert.Equal(Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition.CompositionOutcome.Composed,result.Outcome);
        Assert.NotNull(result.Candidate);
        Assert.Single(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model.RiskUnitModel.ReadLegs(result.Candidate,replay,command.EvaluatedAtUtc));
        var again=await reopened.Market.CommitAsync(preparation,default);
        Assert.Equal(restored.Digest,again.Digest);
        Assert.Equal(domain.Digest,CompositionSnapshotAdapter.From(again.Snapshot).Digest);
        var tampered=restored with { Snapshot=restored.Snapshot with { MaximumSourceClockLeadMilliseconds=0 } };
        Assert.Throws<InvalidDataException>(()=>CompositionPreparationService.Validate(tampered));
        var strict=CompositionFixture.Seal(command with { MarketSnapshot=replay with { MaximumSourceClockLeadMilliseconds=0 } });
        Assert.Throws<CompositionException>(()=>new Composer(new Black76ComposerPricer()).Calculate(strict));
    }

    sealed class Source(CompositionMarketPage page):ICompositionMarketSource
    {
        public Task<CompositionMarketPage> ReadAsync(CompositionSnapshotRequest request,string? continuation,CancellationToken token)=>Task.FromResult(page);
    }
    sealed class Clock(DateTimeOffset at):TimeProvider { public override DateTimeOffset GetUtcNow()=>at; }
}
