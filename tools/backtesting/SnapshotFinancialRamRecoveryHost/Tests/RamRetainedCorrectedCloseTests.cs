using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Command;

public sealed class RamRetainedCorrectedCloseTests
{
    static RamRetainedAccountingCorrectionContract Contract(RamRetainedFinancialRecoveryBinding b)=>new(
        RamRetainedAccountingCorrectionContract.Version,b.OriginalRunId,b.PortfolioId,b.BookId,b.FundId,b.GrantId,b.OpeningOperationId,Guid.NewGuid(),
        2,new string('a',64),300112.5m,new(null!,"original","transport"),null!,Guid.NewGuid(),Guid.NewGuid())
        {CommandDirectory=Path.GetFullPath("correction-commands")};
    static BrokerSubmissionRecovery Closed(RamRetainedFinancialRecoveryBinding b,RamRetainedAccountingCorrectionContract c)
    {
        var original=RamRetainedPrincipalAccountingTests.Opening(b);var opening=original.Orders[0];
        var request=opening.Request with{OperationId=c.ClosingOperationId,BrokerOrderId="ESD/101/701/1/1",IsClosing=true,
            Legs=[opening.Request.Legs[0] with{SignedQuantity=-1}]};
        var id=opening.Identity! with{OperationId=c.ClosingOperationId,OrderId=1,DecisionId=b.CloseDecisionId};
        var fill=original.Observations[0] with{ObservationId=Guid.NewGuid(),OperationId=c.ClosingOperationId,BrokerOrderId=request.BrokerOrderId,
            ExternalExecutionId="existing-close",SignedQuantity=-1,Price=6027.25m};
        var fee=fill with{Kind=BrokerObservationKind.Commission,ObservationId=Guid.NewGuid(),SignedQuantity=0,Price=0,Commission=1};
        return original with{Orders=[opening,new(request,id,1,1,true,false)],Observations=[..original.Observations,fill,fee],
            Identities=[opening.Identity!,id],Account=original.Account with{CashBalance=101248}};
    }
    [Fact] public void OnlyTheExistingConfirmedCloseIsEligibleForAccounting()
    {
        var b=RamRetainedPrincipalAccountingTests.Binding();var c=Contract(b);c.Require(b);
        var actual=RamRetainedCorrectedCloseAccounting.RequireExistingFilledClose(b,c,Closed(b,c));
        Assert.Equal(c.ClosingOperationId,actual.Request.OperationId);Assert.True(actual.Request.IsClosing);
    }
    [Theory][InlineData("unfilled")][InlineData("foreign-close")][InlineData("duplicate-close")][InlineData("altered-fill")]
    public void UnresolvedOrDifferentBrokerFactsCannotBecomeCorrectiveAccounting(string fault)
    {
        var b=RamRetainedPrincipalAccountingTests.Binding();var c=Contract(b);var actual=Closed(b,c);var close=actual.Orders[1];
        actual=fault switch{
            "unfilled"=>actual with{Orders=[actual.Orders[0],close with{Filled=false}]},
            "foreign-close"=>actual with{Orders=[actual.Orders[0],close with{Request=close.Request with{OperationId=Guid.NewGuid()}}]},
            "duplicate-close"=>actual with{Orders=[..actual.Orders,close]},
            _=>actual with{Observations=actual.Observations.Select(o=>o.OperationId==c.ClosingOperationId&&o.Kind==BrokerObservationKind.Execution?o with{SignedQuantity=-15}:o).ToArray()}};
        Assert.Throws<InvalidDataException>(()=>RamRetainedCorrectedCloseAccounting.RequireExistingFilledClose(b,c,actual));
    }
    [Theory][InlineData("journal")][InlineData("operation")][InlineData("cash")][InlineData("asset")]
    public void AnUnrelatedOrInconsistentCorrectionCannotAuthorizeClosingPostings(string fault)
    {
        var b=RamRetainedPrincipalAccountingTests.Binding();var c=Contract(b);
        var receipt=new RamRetainedAccountingCorrectionReceipt(b.OriginalRunId,c.ReversalOperationId,2,c.OriginalPrincipalJournalHash,4,9,99999,0,
            new LedgerPostingBatchCompletedEvent{OperationId=c.ReversalOperationId,PortfolioId=b.PortfolioId});
        RamRetainedCorrectedCloseAccounting.RequireCorrectionReceipt(c,receipt,99999);
        receipt=fault switch{"journal"=>receipt with{OriginalPrincipalJournalId=3},"operation"=>receipt with{ReversalOperationId=Guid.NewGuid()},
            "cash"=>receipt with{CashAfterReversal=100000},_=>receipt with{AssetAfterReversal=1}};
        Assert.Throws<InvalidDataException>(()=>RamRetainedCorrectedCloseAccounting.RequireCorrectionReceipt(c,receipt,99999));
    }
}
