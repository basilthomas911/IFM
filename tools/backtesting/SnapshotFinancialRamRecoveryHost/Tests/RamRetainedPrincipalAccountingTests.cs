using Ifm.SnapshotFinancialRamRecoveryHost;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.GeneralLedger.Model;

public sealed class RamRetainedPrincipalAccountingTests
{
    static readonly DateTime Now=new(2026,11,4,14,30,3,DateTimeKind.Utc);
    internal static RamRetainedFinancialRecoveryBinding Binding()=>new(Guid.NewGuid(),101,701,201,"Original","ES20261218",
        Guid.NewGuid(),Guid.NewGuid(),"Emulator/Original/ES/Daily",1,1,Guid.NewGuid(),Guid.NewGuid(),401,1,
        Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Now,null!,null!,null!,null!,null!,null!,[],null!,null!);
    internal static BrokerSubmissionRecovery Opening(RamRetainedFinancialRecoveryBinding b)
    {
        var component=b.OpeningDecisionId;
        var request=new BrokerOrderRequest(b.Account,BrokerEnvironment.Emulator,"ESD/101/701/401/1",b.OpeningOperationId,
            component,BrokerOrderShape.FuturesOutright,false,[new(component,b.Contract,1,null,null,null,50)],
            6002.25m,6002.25m,6002.25m,.25m,Now.AddSeconds(2),"approval","reference",50000,1000);
        var id=new BrokerSubmissionIdentity(b.OpeningOperationId,1,b.Lane,b.OpeningDecisionId,"original",101,701,401,1,b.GrantId,7);
        var fill=new BrokerObservation{Kind=BrokerObservationKind.Execution,ObservationId=Guid.NewGuid(),AccountAlias=b.Account,
            BrokerOrderId=request.BrokerOrderId,OperationId=b.OpeningOperationId,ComponentId=component,LegId=component,
            ContractId=b.Contract,ExternalExecutionId="original-fill",SignedQuantity=1,Price=6002.25m,OccurredAtUtc=Now};
        var fee=fill with{Kind=BrokerObservationKind.Commission,ObservationId=Guid.NewGuid(),Price=0,SignedQuantity=0,Commission=1};
        return new(b.Account,1,1,6,5,new(b.Account,"USD",99999,99999,true,true,1,Now,[]),
            [new(request,id,1,1,true,false)],[fill,fee],[id],[]);
    }
    static PostFundTransactionsCommand Command(RamRetainedFinancialRecoveryBinding b,RamRetainedPrincipalAccountingProof.OpeningFacts f)
    {
        LedgerPostingRequest Item(LedgerTransactionKind kind,decimal amount,string fill)=>new(){BookId=b.BookId,FundId=b.FundId,
            TransactionKind=kind,Currency="USD",Amount=amount,Source=new(){System="IBKR-Emulator",SourceEventId=f.FillId,
                OrderId=b.OpeningOrderId,TradeId=b.TradeId,FillId=fill}};
        var c=new PostFundTransactionsCommand{CommandId=b.OpeningOperationId,OperationId=b.OpeningOperationId,PortfolioId=b.PortfolioId,
            Body=new(){BookId=b.BookId,Items=[Item(LedgerTransactionKind.TradeSettlement,f.Principal,f.ExternalExecutionId),
                Item(LedgerTransactionKind.Commission,f.Commission,f.ExternalExecutionId+":commission")]}};
        return c with{InputSha256=FinancialCanonicalHash.Request(c)};
    }
    [Fact] public void HistoricalPrincipalOpeningPreservesExactPrincipalAndFeeInsteadOfVariationReinterpretation()
    {
        var b=Binding();var coverage=Opening(b);var f=RamRetainedPrincipalAccountingProof.RequireOpening(b,coverage);
        Assert.Equal(300112.50m,f.Principal);Assert.Equal(1,f.Commission);
        RamRetainedPrincipalAccountingProof.RequireCommand(b,f,Command(b,f));
        Assert.Equal(-200113.50m,100000m-f.Principal-f.Commission);
        Assert.Equal(101248m,100000m-300112.50m-1m+301362.50m-1m);
    }
    [Theory][InlineData("run-account")][InlineData("grant")][InlineData("operation")][InlineData("quantity")][InlineData("unfilled")]
    public void ForeignOrUnconfirmedOpeningCannotSelectHistoricalPrincipal(string fault)
    {
        var b=Binding();var c=Opening(b);var order=c.Orders[0];
        c=fault switch{
            "run-account"=>c with{AccountAlias="Other"},
            "grant"=>c with{Orders=[order with{Identity=order.Identity! with{GrantId=Guid.NewGuid()}}]},
            "operation"=>c with{Orders=[order with{Request=order.Request with{OperationId=Guid.NewGuid()}}]},
            "quantity"=>c with{Orders=[order with{FilledUnits=15}]},
            _=>c with{Orders=[order with{Filled=false}]}};
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalAccountingProof.RequireOpening(b,c));
    }
    [Theory][InlineData("variation")][InlineData("amount")][InlineData("foreign-source")][InlineData("changed-input-hash")]
    public void OnlyExactOriginalPrincipalPostingCanContinue(string fault)
    {
        var b=Binding();var f=RamRetainedPrincipalAccountingProof.RequireOpening(b,Opening(b));var c=Command(b,f);
        if(fault=="changed-input-hash")c=c with{InputSha256="changed"};
        else{
            var items=c.Body.Items;
            items=fault switch{
                "variation"=>[items[1]],
                "amount"=>[items[0] with{Amount=1},items[1]],
                _=>[items[0] with{Source=items[0].Source with{SourceEventId=Guid.NewGuid()}},items[1]]};
            c=c with{Body=c.Body with{Items=items}};c=c with{InputSha256=FinancialCanonicalHash.Request(c)};
        }
        Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalAccountingProof.RequireCommand(b,f,c));
    }

    static LedgerPostingRule Rule(LedgerTransactionKind kind,int debit,int credit)=>new(Guid.NewGuid(),1,"original-rule",kind,
        new(debit,1),new(credit,1),true,new(304,1),new(305,1));
    [Theory][InlineData(304,true)][InlineData(301,false)]
    public void PrincipalContinuationRequiresAssetRatherThanCashRealization(int realizedDebit,bool compatible)
    {
        var b=Binding();var config=new FinancialPostingConfiguration(b.BookId,b.FundId,new(),
            [Rule(LedgerTransactionKind.TradeSettlement,304,301),Rule(LedgerTransactionKind.RealizedPnl,realizedDebit,306)],true,new(2026,11,4));
        if(compatible)RamRetainedPrincipalAccountingProof.RequireClosingRules(b,config);
        else Assert.Throws<InvalidDataException>(()=>RamRetainedPrincipalAccountingProof.RequireClosingRules(b,config));
    }
    [Fact] public void ActualPostingModelShowsWhyMixedRetainedRulesMustNotExecute()
    {
        var settlement=Rule(LedgerTransactionKind.TradeSettlement,304,301);var fee=Rule(LedgerTransactionKind.Commission,303,301);
        var realized=Rule(LedgerTransactionKind.RealizedPnl,301,306);
        PlannedLedgerLine[] Lines(LedgerPostingRule rule,decimal amount)=>LedgerPostingModel.Calculate(new(){BookId=201,FundId=701,
            TransactionKind=rule.Kind,Currency="USD",Amount=amount,PostingRule=new(){RuleId=rule.RuleId,Version=rule.Version,ContentHash=rule.ContentHash},
            MovementEvidence=new(){Status=MovementStatus.Confirmed,SourceReference="actual-filled-close"}},rule,previousUnrealized:0).Lines.ToArray();
        var lines=Lines(settlement,-301362.50m).Concat(Lines(fee,1m)).Concat(Lines(realized,1250m)).ToArray();
        decimal Change(int account)=>lines.Where(l=>l.Account.AccountId==account).Sum(l=>l.Debit-l.Credit);
        Assert.Equal(102498m,-200113.50m+Change(301));
        Assert.Equal(-1250m,300112.50m+Change(304));
        Assert.Equal(1250m,102498m-101248m);
    }
}
