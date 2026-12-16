using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.TradeBroker.Contracts;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyAccountingCheckpointTests
{
    static readonly Guid Grant = Guid.NewGuid(), Owner = Guid.NewGuid();
    static BrokerSubmissionRecovery Coverage() => new("paper",1,1,10,1,
        new("paper","USD",50000,50000,true,true,1,DateTime.UnixEpoch,[]),[],[],[],[]);

    [Fact]
    public async Task Quote_and_clock_only_revisions_do_not_repeat_successful_accounting()
    {
        var checkpoint = new EsDailyAccountingCheckpoint();
        var calls = 0;
        Task Reconcile() { calls++; return Task.CompletedTask; }
        var original = Coverage();
        Assert.True(await checkpoint.ReconcileAsync(Grant,Owner,original,Reconcile));
        var refreshed = original with { CommitRevision=11, ObservationSequence=2,
            Account=original.Account with { SourceSequence=11,AsOfUtc=DateTime.UnixEpoch.AddSeconds(1),AvailableFunds=25000 } };
        Assert.False(await checkpoint.ReconcileAsync(Grant,Owner,refreshed,Reconcile));
        Assert.Equal(1,calls);
        Assert.Equal(1,checkpoint.CompletedCuts);
        Assert.Equal(1,checkpoint.UnchangedChecks);
    }

    [Fact]
    public async Task Failed_reconciliation_is_not_acknowledged_and_restarts_are_cold()
    {
        var checkpoint = new EsDailyAccountingCheckpoint();
        await Assert.ThrowsAsync<IOException>(() => checkpoint.ReconcileAsync(Grant,Owner,Coverage(),() => throw new IOException()));
        Assert.Equal(0,checkpoint.CompletedCuts);
        Assert.True(await checkpoint.ReconcileAsync(Grant,Owner,Coverage(),() => Task.CompletedTask));
        Assert.True(await new EsDailyAccountingCheckpoint().ReconcileAsync(Grant,Owner,Coverage(),() => Task.CompletedTask));
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("incomplete")]
    [InlineData("owner")]
    [InlineData("generation")]
    [InlineData("fill")]
    [InlineData("commission")]
    [InlineData("identity")]
    [InlineData("grant")]
    [InlineData("owner-generation")]
    [InlineData("order")]
    [InlineData("cancel")]
    [InlineData("position")]
    [InlineData("currency")]
    public async Task Every_material_change_requires_reconciliation(string change)
    {
        var checkpoint = new EsDailyAccountingCheckpoint();
        var original = Coverage();
        var changed = change switch
        {
            "cash" => original with { Account=original.Account with { CashBalance=49999 } },
            "incomplete" => original with { Account=original.Account with { Complete=false } },
            "owner" => original with { OwnerEpoch=2 },
            "generation" => original with { BrokerGeneration=2 },
            "position" => original with { Account=original.Account with { Positions=[new("ES20261218",1,6000)] } },
            "currency" => original with { Account=original.Account with { Currency="CAD" } },
            "fill" or "commission" => original with { Observations=[new() { Kind=change=="fill" ? BrokerObservationKind.Execution : BrokerObservationKind.Commission,
                ObservationId=Guid.NewGuid(),AccountAlias="paper",BrokerOrderId="order",Price=6000,Commission=1 }] },
            "identity" => original with { Identities=[new(Guid.NewGuid(),1,"lane",Guid.NewGuid(),"key",1,2,3,4,Grant,1)] },
            "order" or "cancel" => original with { Orders=[new(new("paper",BrokerEnvironment.Emulator,"order",Guid.NewGuid(),Guid.NewGuid(),
                BrokerOrderShape.FuturesOutright,false,[],6000,5900,6100,.25m,DateTime.UnixEpoch.AddDays(1),"hash","hash",25000,1000),null,1,0,false,change=="cancel")] },
            _ => original
        };
        Assert.True(await checkpoint.ReconcileAsync(Grant,Owner,original,() => Task.CompletedTask));
        Assert.True(await checkpoint.ReconcileAsync(change=="grant" ? Guid.NewGuid() : Grant,
            change=="owner-generation" ? Guid.NewGuid() : Owner,changed,() => Task.CompletedTask));
    }
}
