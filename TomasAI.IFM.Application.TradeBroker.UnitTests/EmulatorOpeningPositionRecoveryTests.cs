using System.Text.Json;
using Xunit;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class EmulatorOpeningPositionRecoveryTests
{
    sealed class Clock:IEmulatorClock {public DateTime UtcNow{get;set;}=new(2026,11,28,20,0,0,DateTimeKind.Utc);}
    static (EmulatorLedger Ledger,EmulatorRecoveredOpening[] Openings,Clock Clock) Fixture(IEmulatorLedgerStore store)
    {
        var clock=new Clock();var ledger=new EmulatorLedger(EmulatorScenario.Development("EMU"),clock,store);
        var request=new FrameworkOrderRequest("EMU","existing",Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.FuturesOutright,false,
            [new(Guid.NewGuid(),"P7525",-1,null,null,null,50)],-1,-1,-1,.05m,clock.UtcNow.AddMinutes(1),"approved","reference",100,100);
        ledger.Place(request);Assert.True(ledger.TryMatch("existing",[new("P7525",1,1,1,1,clock.UtcNow,1,1)]));
        var a=new EmulatorRecoveredOpening("1001","opening-a",[
            new("C8500","a1",1,1,.65m,1,50),new("C8450","a2",-1,8.7m,.65m,1,50),
            new("P7525","a3",-1,1,.65m,1,50),new("P7475","a4",1,1,.65m,1,50)]);
        var b=new EmulatorRecoveredOpening("1101","opening-b",[
            new("C8450","b1",1,1,.65m,50,50),new("C8400","b2",-1,14.05m,.65m,50,50),
            new("P7700","b3",-1,1,.65m,50,50),new("P7650","b4",1,1,.65m,50,50)]);
        var journal=100L;
        var evidence=new[]{a,b}.SelectMany(o=>o.Legs.SelectMany(l=>new[]{
            new EmulatorHistoricalCashEvidence(++journal,new string('A',64),o.BrokerOrderPrefix,l.ExternalExecutionId,
                -l.SignedQuantity*l.Price*l.OriginalMultiplier,clock.UtcNow.AddDays(-1),EmulatorHistoricalCashReason.OpeningCarryForward),
            new EmulatorHistoricalCashEvidence(++journal,new string('A',64),o.BrokerOrderPrefix,l.ExternalExecutionId+":commission",
                -l.Commission,clock.UtcNow.AddDays(-1),EmulatorHistoricalCashReason.OpeningCarryForward)})).ToArray();
        ledger.ReconcileHistoricalCash(Guid.NewGuid(),ledger.LedgerHash,evidence);
        return(ledger,[a,b],clock);
    }

    [Fact]
    public void RestoresNetExposureWithoutRecreditingCarriedCashOrPublishingExecutionsAndSurvivesRestart()
    {
        var store=new InMemoryEmulatorLedgerStore();var(ledger,openings,_)=Fixture(store);
        var before=store.Load()!;var hash=ledger.LedgerHash;var operation=Guid.NewGuid();
        var receipt=ledger.RecoverHistoricalOpeningPositions(operation,hash,new string('B',64),openings);
        Assert.Equal(377.30m,receipt.CashAdjustment);Assert.Equal(before.Cash+377.30m,ledger.Snapshot().CashBalance);
        var positions=ledger.Snapshot().Positions;
        Assert.Equal(-2,positions.Single(x=>x.ContractId=="P7525").SignedQuantity);
        Assert.DoesNotContain(positions,x=>x.ContractId=="C8450");Assert.Equal(6,positions.Length);
        var after=store.Load()!;
        Assert.Equal(JsonSerializer.Serialize(before.Orders),JsonSerializer.Serialize(after.Orders));
        Assert.Equal(JsonSerializer.Serialize(before.Observations),JsonSerializer.Serialize(after.Observations));
        Assert.Equal(before.Journal,after.Journal.Take(before.Journal.Length));
        var restarted=new EmulatorLedger(EmulatorScenario.Development("EMU"),new Clock(),store);var committed=restarted.LedgerHash;
        Assert.Equal(JsonSerializer.Serialize(receipt),JsonSerializer.Serialize(restarted.RecoverHistoricalOpeningPositions(operation,hash,new string('B',64),openings.Reverse().ToArray())));
        Assert.Equal(committed,restarted.LedgerHash);
        Assert.Throws<InvalidDataException>(()=>restarted.RecoverHistoricalOpeningPositions(Guid.NewGuid(),committed,new string('B',64),openings));
    }

    [Theory]
    [InlineData("wrong-price")][InlineData("wrong-commission")][InlineData("missing-leg")][InlineData("wrong-carry-prefix")]
    public void InvalidHistoricalEvidenceRollsBackEveryPositionAndCashChange(string fault)
    {
        var store=new InMemoryEmulatorLedgerStore();var(ledger,items,_)=Fixture(store);var hash=ledger.LedgerHash;
        items[1]=items[1] with {Legs=[..items[1].Legs]};
        if(fault=="wrong-price")items[1].Legs[0]=items[1].Legs[0] with{Price=2};
        if(fault=="wrong-commission")items[1].Legs[0]=items[1].Legs[0] with{Commission=1};
        if(fault=="missing-leg")items[1]=items[1] with{Legs=items[1].Legs[..3]};
        if(fault=="wrong-carry-prefix")items[1]=items[1] with{BrokerOrderPrefix="unknown"};
        Assert.Throws<InvalidDataException>(()=>ledger.RecoverHistoricalOpeningPositions(Guid.NewGuid(),hash,new string('B',64),items));
        Assert.Equal(hash,ledger.LedgerHash);
    }

    [Fact]
    public void ExpiredUnfilledOrdersRetainCapitalUntilObservedTerminalCancellationAndCannotMatchQuotes()
    {
        var store=new InMemoryEmulatorLedgerStore();var(ledger,_,clock)=Fixture(store);
        var request=new FrameworkOrderRequest("EMU","expired",Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.FuturesOutright,false,
            [new(Guid.NewGuid(),"ES",1,null,null,null,50)],10,10,10,.25m,clock.UtcNow.AddMinutes(1),"approved","reference",5945,5945);
        ledger.Place(request);Assert.Equal(ledger.Snapshot().CashBalance-5945,ledger.Snapshot().AvailableFunds);
        clock.UtcNow=clock.UtcNow.AddMinutes(2);
        Assert.Equal(ledger.Snapshot().CashBalance-5945,ledger.Snapshot().AvailableFunds);
        Assert.False(ledger.TryMatch("expired",[new("ES",10,10,1,1,clock.UtcNow,1,2)]));
        Assert.Equal(ledger.Snapshot().CashBalance,ledger.Snapshot().AvailableFunds);
        Assert.Single(ledger.Reconcile("expired"),x=>x.Kind==FrameworkObservationKind.Cancelled&&x.ExecutionFinal&&x.Category=="EM.ORDER.EXPIRED");
        var before=ledger.Snapshot().CashBalance;ledger.Cancel(new("EMU","expired",Guid.NewGuid(),1));
        Assert.Equal(before,ledger.Snapshot().CashBalance);
        Assert.DoesNotContain(ledger.Reconcile("expired"),x=>x.Kind==FrameworkObservationKind.Execution);
    }

    sealed class FailingStore:IEmulatorLedgerStore
    {
        readonly InMemoryEmulatorLedgerStore inner=new();public bool Before,After;
        public EmulatorLedgerCheckpoint? Load()=>inner.Load();
        public void Save(EmulatorLedgerCheckpoint value){if(Before)throw new IOException("before");inner.Save(value);if(After)throw new IOException("lost reply");}
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void UncertainPositionRecoveryCommitConfirmsTheFrozenOutcomeOnce(bool committed)
    {
        var store=new FailingStore();var(ledger,items,_)=Fixture(store);var hash=ledger.LedgerHash;
        var before=ledger.Snapshot().CashBalance;var operation=Guid.NewGuid();store.Before=!committed;store.After=committed;
        Assert.Throws<IOException>(()=>ledger.RecoverHistoricalOpeningPositions(operation,hash,new string('B',64),items));
        Assert.False(ledger.Snapshot().Complete);Assert.Equal(before,ledger.Snapshot().CashBalance);
        store.Before=false;store.After=false;
        ledger.RecoverHistoricalOpeningPositions(operation,hash,new string('B',64),items);
        Assert.Equal(before+377.30m,ledger.Snapshot().CashBalance);Assert.Single(store.Load()!.PositionRecoveries!);
        Assert.Equal(6,ledger.Snapshot().Positions.Length);
    }
}
