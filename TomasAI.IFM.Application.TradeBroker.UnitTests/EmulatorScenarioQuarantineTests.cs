using Xunit;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;

namespace TomasAI.IFM.Application.TradeBroker.UnitTests;

public sealed class EmulatorScenarioQuarantineTests
{
    static FrameworkOrderRequest Order(string id,int quantity,decimal limit)=>new("EMU",id,Guid.NewGuid(),Guid.NewGuid(),
        FrameworkOrderShape.FuturesOutright,quantity<0,[new(Guid.NewGuid(),"ES",quantity,null,null,null,1)],
        limit,limit,limit,.25m,DateTime.UtcNow.AddMinutes(5),"approval","reference",1000,1000);

    [Fact]
    public void Whole_scenario_reverses_cash_and_commissions_without_changing_original_fills_and_replays_after_restart()
    {
        var store=new InMemoryEmulatorLedgerStore();var scenario=EmulatorScenario.Development("EMU");
        var ledger=new EmulatorLedger(scenario,new SystemEmulatorClock(),store);
        ledger.Place(Order("opening",2,7353));
        Assert.True(ledger.TryMatch("opening",[new("ES",7353,7353,2,2,DateTime.UtcNow,1,1)]));
        ledger.Place(Order("closing",-2,-7800));
        Assert.True(ledger.TryMatch("closing",[new("ES",7801.25m,7801.25m,2,2,DateTime.UtcNow,1,2)]));
        Assert.Equal(1_000_893.90m,ledger.Snapshot().CashBalance);
        var original=ledger.Journal.ToArray();var originalFills=ledger.Reconcile("closing").ToArray();
        var operation=Guid.NewGuid();var evidence=new string('A',64);
        var receipt=ledger.QuarantineClosedScenarios(operation,evidence,["opening","closing"]);
        Assert.Equal(-893.90m,receipt.CashReversal);
        Assert.Equal(1_000_000m,ledger.Snapshot().CashBalance);
        Assert.Empty(ledger.Snapshot().Positions);
        Assert.Equal(original,ledger.Journal.Take(original.Length));
        Assert.Equal(originalFills,ledger.Reconcile("closing"));
        var restarted=new EmulatorLedger(scenario,new SystemEmulatorClock(),store);var hash=restarted.LedgerHash;
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(receipt),System.Text.Json.JsonSerializer.Serialize(restarted.QuarantineClosedScenarios(operation,evidence,["closing","opening"])));
        Assert.Equal(hash,restarted.LedgerHash);
        Assert.Equal(1_000_000m,restarted.Snapshot().CashBalance);
        Assert.Throws<InvalidDataException>(()=>restarted.QuarantineClosedScenarios(operation,new string('B',64),["closing","opening"]));
        Assert.Equal(hash,restarted.LedgerHash);
    }

    [Fact]
    public void Incomplete_scenario_is_rejected_without_reopening_or_changing_cash()
    {
        var ledger=new EmulatorLedger(EmulatorScenario.Development("EMU"),new SystemEmulatorClock());
        ledger.Place(Order("opening",2,7353));
        Assert.True(ledger.TryMatch("opening",[new("ES",7353,7353,2,2,DateTime.UtcNow,1,1)]));
        var hash=ledger.LedgerHash;
        Assert.Throws<InvalidDataException>(()=>ledger.QuarantineClosedScenarios(Guid.NewGuid(),new string('A',64),["opening"]));
        Assert.Equal(hash,ledger.LedgerHash);
        Assert.Equal(2,Assert.Single(ledger.Snapshot().Positions).SignedQuantity);
    }
}
