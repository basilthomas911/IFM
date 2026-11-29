using System.Text.Json;
using Xunit;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class EmulatorHistoricalCashReconciliationTests
{
    static (EmulatorLedger Ledger, EmulatorHistoricalCashEvidence[] Evidence) Fixture(IEmulatorLedgerStore store)
    {
        var ledger = new EmulatorLedger(EmulatorScenario.Development("EMU"),new SystemEmulatorClock(),store);
        var legs = new[] { (-1,12.45m), (1,1m), (-1,1m), (1,1m) };
        var order = new FrameworkOrderRequest("EMU","opening",Guid.NewGuid(),Guid.NewGuid(),FrameworkOrderShape.IronCondor,false,
            legs.Select((x,i) => new FrameworkOrderLeg(Guid.NewGuid(),"ES"+i,x.Item1,null,null,null,1)).ToArray(),
            -11.45m,-11.45m,-11.45m,.05m,DateTime.UtcNow.AddMinutes(5),"approval","reference",1000,1000);
        ledger.Place(order);
        Assert.True(ledger.TryMatch("opening",legs.Select((x,i) => new EmulatorQuote("ES"+i,x.Item2,x.Item2,1,1,DateTime.UtcNow,1,i+1)).ToArray()));
        var fills = ledger.Reconcile("opening").Where(x => x.Kind == FrameworkObservationKind.Execution).ToArray();
        var items = new List<EmulatorHistoricalCashEvidence> {
            new(101,new string('A',64),"missing-1601","execution-and-fees-1601",5.10m,DateTime.UtcNow.AddDays(-1),EmulatorHistoricalCashReason.OpeningCarryForward),
            new(201,new string('B',64),"missing-1701","execution-and-fees-1701",649.90m,DateTime.UtcNow.AddDays(-1),EmulatorHistoricalCashReason.OpeningCarryForward)
        };
        items.AddRange(fills.Select((x,i) => new EmulatorHistoricalCashEvidence(1805+i,new string('C',64),"opening",
            "MultiplierReconciliation:"+x.ExternalExecutionId,-x.SignedQuantity*x.Price*49,x.OccurredAtUtc,
            EmulatorHistoricalCashReason.OpeningMultiplierCorrection,50)));
        return (ledger,items.ToArray());
    }

    [Fact]
    public void CorrectionPreservesEveryOriginalFactAndReplaysExactlyAfterFileRestart()
    {
        var path = Path.Combine(Path.GetTempPath(),"ifm-historical-cash-"+Guid.NewGuid()+".json");
        try
        {
            using (var store = new FileEmulatorLedgerStore(path))
            {
                var (ledger,items) = Fixture(store);
                var before = store.Load()!;
                var hash = ledger.LedgerHash;
                var operation = Guid.NewGuid();
                var receipt = ledger.ReconcileHistoricalCash(operation,hash,items);
                Assert.Equal(1216.05m,receipt.CashAdjustment);
                Assert.Equal(before.Cash+1216.05m,ledger.Snapshot().CashBalance);
                var after = store.Load()!;
                Assert.Equal(JsonSerializer.Serialize(before.Orders),JsonSerializer.Serialize(after.Orders));
                Assert.Equal(JsonSerializer.Serialize(before.Observations),JsonSerializer.Serialize(after.Observations));
                Assert.Equal(JsonSerializer.Serialize(before.Positions),JsonSerializer.Serialize(after.Positions));
                Assert.Equal(before.Journal,after.Journal.Take(before.Journal.Length));
                Assert.Equal(before.CommitRevision+1,after.CommitRevision);
                Assert.Equal("HistoricalCashReconciliation",after.Journal.Last().Kind);
                var restarted = new EmulatorLedger(EmulatorScenario.Development("EMU"),new SystemEmulatorClock(),store);
                var committedHash = restarted.LedgerHash;
                Assert.Equal(JsonSerializer.Serialize(receipt),JsonSerializer.Serialize(restarted.ReconcileHistoricalCash(operation,hash,items.Reverse().ToArray())));
                Assert.Equal(committedHash,restarted.LedgerHash);
                Assert.Throws<InvalidDataException>(() => restarted.ReconcileHistoricalCash(Guid.NewGuid(),committedHash,items));
                Assert.Throws<InvalidDataException>(() => restarted.ReconcileHistoricalCash(operation,hash,items.Select((x,i) => i==0 ? x with { CashMovement=6.10m } : x).ToArray()));
                Assert.Equal(committedHash,restarted.LedgerHash);
            }
            using var reloadedStore = new FileEmulatorLedgerStore(path);
            var reloaded = new EmulatorLedger(EmulatorScenario.Development("EMU"),new SystemEmulatorClock(),reloadedStore);
            Assert.Single(reloadedStore.Load()!.HistoricalCashReconciliations!);
            Assert.Equal(1_001_224.90m,reloaded.Snapshot().CashBalance);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData("wrong-multiplier")]
    [InlineData("wrong-cash")]
    [InlineData("existing-carry-order")]
    [InlineData("recent-carry")]
    [InlineData("incomplete-legs")]
    [InlineData("duplicate-journal")]
    [InlineData("stale-checkpoint")]
    public void InvalidEvidenceCannotChangeCashOrHistory(string fault)
    {
        var store = new InMemoryEmulatorLedgerStore();
        var (ledger,items) = Fixture(store);
        var hash = ledger.LedgerHash;
        var suppliedHash = hash;
        switch (fault)
        {
            case "wrong-multiplier": items[2] = items[2] with { VerifiedMultiplier=5 }; break;
            case "wrong-cash": items[2] = items[2] with { CashMovement=123 }; break;
            case "existing-carry-order": items[0] = items[0] with { BrokerOrderId="opening" }; break;
            case "recent-carry": items[0] = items[0] with { OccurredAtUtc=DateTime.UtcNow.AddDays(1) }; break;
            case "incomplete-legs": items=items[..^1]; break;
            case "duplicate-journal": items[1]=items[1] with { JournalId=items[0].JournalId }; break;
            case "stale-checkpoint": suppliedHash=new string('D',64); break;
        }
        Assert.ThrowsAny<Exception>(() => ledger.ReconcileHistoricalCash(Guid.NewGuid(),suppliedHash,items));
        Assert.Equal(hash,ledger.LedgerHash);
    }

    sealed class FaultStore : IEmulatorLedgerStore
    {
        public readonly InMemoryEmulatorLedgerStore Inner = new();
        public bool Before,After;
        public EmulatorLedgerCheckpoint? Load() => Inner.Load();
        public void Save(EmulatorLedgerCheckpoint value)
        {
            if (Before) throw new IOException("before-save");
            Inner.Save(value);
            if (After) throw new IOException("lost-save-reply");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UncertainCommitRetriesTheFrozenCorrectionOnce(bool committedBeforeFailure)
    {
        var store = new FaultStore();
        var (ledger,items) = Fixture(store);
        var hash = ledger.LedgerHash;
        var cash = ledger.Snapshot().CashBalance;
        var operation = Guid.NewGuid();
        store.Before=!committedBeforeFailure;store.After=committedBeforeFailure;
        Assert.Throws<IOException>(() => ledger.ReconcileHistoricalCash(operation,hash,items));
        Assert.False(ledger.Snapshot().Complete);
        Assert.Equal(cash,ledger.Snapshot().CashBalance);
        store.Before=false;store.After=false;
        var receipt = ledger.ReconcileHistoricalCash(operation,hash,items);
        Assert.Equal(cash+1216.05m,receipt.CashAfter);
        Assert.Single(store.Load()!.HistoricalCashReconciliations!);
        Assert.Single(store.Load()!.Journal,x => x.Kind=="HistoricalCashReconciliation");
    }
}
