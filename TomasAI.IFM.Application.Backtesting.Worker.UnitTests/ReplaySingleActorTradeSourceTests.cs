using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Worker.ResultViews;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;

public sealed class ReplaySingleActorTradeSourceTests
{
    static readonly DateTimeOffset At = new(2026,11,4,14,35,0,TimeSpan.Zero);

    static EsDailySingleActorEvidence Evidence() => new(
        new EsDailyExecutionGrant { PortfolioId=101,FundId=701,AccountAlias="Replay",CommittedEventId=42,Envelope=new(){GrossContracts=1,PositionSlots=1} },
        new(Guid.NewGuid(),new(2026,11,4),"ES20261218","test"),default!,[],
        new("Replay",1,1,1,0,new("Replay","USD",50000,50000,true,true,1,At.UtcDateTime,[]),[],[],[],[]),
        [],null,false);

    [Fact]
    public async Task An_owner_without_submission_evidence_reports_no_trades()
    {
        var source=new ReplaySingleActorTradeSource(() => null,Substitute.For<IEventSourceActorDbContext>(),101,701,"Replay");
        Assert.Empty(await source.ReadAsync(At,default));
    }

    [Theory]
    [InlineData("portfolio")][InlineData("fund")][InlineData("grant-account")]
    [InlineData("broker-account")][InlineData("epoch")][InlineData("incomplete")][InlineData("uncommitted")]
    public async Task A_flat_account_is_insufficient_when_execution_ownership_does_not_match(string change)
    {
        var proof=Evidence();
        proof=change switch {
            "portfolio" => proof with { Grant=proof.Grant with { PortfolioId=102 } },
            "fund" => proof with { Grant=proof.Grant with { FundId=702 } },
            "grant-account" => proof with { Grant=proof.Grant with { AccountAlias="Other" } },
            "broker-account" => proof with { Broker=proof.Broker with { AccountAlias="Other" } },
            "epoch" => proof with { Broker=proof.Broker with { OwnerEpoch=0 } },
            "incomplete" => proof with { Broker=proof.Broker with { Account=proof.Broker.Account with { Complete=false } } },
            _ => proof with { Grant=proof.Grant with { CommittedEventId=0 } }
        };
        var source=new ReplaySingleActorTradeSource(() => proof,Substitute.For<IEventSourceActorDbContext>(),101,701,"Replay");
        var error=await Assert.ThrowsAsync<InvalidDataException>(() => source.ReadAsync(At,default));
        Assert.Equal("BACKTEST.EXECUTION.EVIDENCE_OWNER_MISMATCH",error.Message);
    }

    [Fact]
    public async Task An_in_memory_grant_without_its_original_committed_source_cannot_authenticate_results()
    {
        var events=Substitute.For<IEventSourceActorDbContext>();
        var source=new ReplaySingleActorTradeSource(Evidence,events,101,701,"Replay");
        var error=await Assert.ThrowsAsync<InvalidDataException>(() => source.ReadAsync(At,default));
        Assert.Equal("BACKTEST.EXECUTION.GRANT_NOT_AUTHENTICATED",error.Message);
        await events.Received(1).GetEventLogByEventIdAsync(42,Arg.Any<CancellationToken>());
    }
}
