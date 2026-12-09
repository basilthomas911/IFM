using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplayTradeRoundTripVerifierTests
{
    static readonly DateTime At = new(2026,11,4,14,35,0,DateTimeKind.Utc);
    [Theory][InlineData(false)][InlineData(true)]
    public void Final_flatness_cannot_hide_intermediate_overlapping_exposure(bool overlap)
    {
        TomasAI.IFM.Framework.TradeBroker.Contracts.FrameworkBrokerObservation Fill(int quantity,int sequence) => new(){
            Kind=TomasAI.IFM.Framework.TradeBroker.Contracts.FrameworkObservationKind.Execution,
            ObservationId=Guid.NewGuid(),AccountAlias="synthetic",BrokerOrderId="synthetic",ContractId="ES20261218",
            SourceSequence=sequence,OccurredAtUtc=At.AddSeconds(sequence),SignedQuantity=quantity};
        var executions=overlap?new[]{Fill(1,1),Fill(1,2),Fill(-1,3),Fill(-1,4)}
            :new[]{Fill(1,1),Fill(-1,2),Fill(-1,3),Fill(1,4)};
        Assert.Equal(!overlap,ReplayTradeRoundTripVerifier.HasSingleContractChronology(executions));
    }
    static EstablishedTradeDefinition Trade(int direction)
    {
        ExecutionFillEvidence Fill(int sign,DateTime time)=>new(){ExecutionFillId=Guid.NewGuid(),ExternalExecutionId=Guid.NewGuid().ToString("D"),
            FilledAtUtc=time,SignedQuantity=sign,Price=7600,Commission=1,ContractId="ES20261218"};
        return new(){Status=EstablishedTradeStatus.Closed,EstablishedAtUtc=At,ClosedAtUtc=At.AddMinutes(1),
            Legs=[new(){CashMultiplier=50,ContractId="ES20261218"}],
            OriginalFills=[Fill(direction,At)],ClosingFills=[Fill(-direction,At.AddMinutes(1))],
            DailyFuturesEntry=new(){OpeningWorkflowId=Guid.NewGuid(),ValueDate=new(2026,11,4),EsDaily=new(){
                SessionId=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","synthetic-verifier-fixture"),
                Decision=new(){Id=Guid.NewGuid(),TradeDirection=direction}}}};
    }
    [Theory][InlineData(1)][InlineData(-1)]
    public void Signed_single_ES_roundtrip_with_exact_actual_cost_passes(int direction)
        => Assert.True(ReplayTradeRoundTripVerifier.HasValidFillShape(Trade(direction),1));

    [Theory]
    [InlineData("overlap")][InlineData("partial")][InlineData("commission")][InlineData("duplicate")]
    [InlineData("timestamp")][InlineData("contract")][InlineData("multiplier")][InlineData("side")]
    public void Globally_flat_or_labelled_closed_does_not_hide_bad_per_trade_evidence(string change)
    {
        var trade=Trade(1);var open=trade.OriginalFills[0];var close=trade.ClosingFills[0];
        trade=change switch {
            "overlap"=>trade with{OriginalFills=[open with{SignedQuantity=2,Commission=2}],ClosingFills=[close with{SignedQuantity=-2,Commission=2}]},
            "partial"=>trade with{ClosingFills=[]},
            "commission"=>trade with{ClosingFills=[close with{Commission=0}]},
            "duplicate"=>trade with{ClosingFills=[close with{ExternalExecutionId=open.ExternalExecutionId}]},
            "timestamp"=>trade with{ClosingFills=[close with{FilledAtUtc=At.AddSeconds(-1)}]},
            "contract"=>trade with{ClosingFills=[close with{ContractId="NQ20261218"}]},
            "multiplier"=>trade with{Legs=[trade.Legs[0] with{CashMultiplier=1}]},
            "side"=>trade with{ClosingFills=[close with{SignedQuantity=1}]},
            _=>throw new InvalidOperationException()};
        Assert.False(ReplayTradeRoundTripVerifier.HasValidFillShape(trade,1));
    }
}
