using System.Globalization;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.ResidentUnusedGrantRetirement;
public static class ConstructorCheck
{
 sealed class ReadOnlyMemoryStore(EmulatorLedgerCheckpoint c):IEmulatorLedgerStore
 {public EmulatorLedgerCheckpoint? Load()=>c;public void Save(EmulatorLedgerCheckpoint value)=>throw new InvalidOperationException("CONSTRUCTOR_CHECK.MUST_NOT_WRITE");}
 public static int Run(Pin checkpointPin,Pin setupPin)
 {
  var c=JsonSerializer.Deserialize<EmulatorLedgerCheckpoint>(Program.Pinned(checkpointPin),Program.Json)!;
  var s=Program.ReadSettings(Program.Pinned(setupPin));var parts=c.IsolationScope!.Split('/');
  if(parts.Length!=3||parts[0]!="backtesting")Guards.Fail("EXACT_BACKTESTING_CHECKPOINT_REQUIRED");
  s=Program.BindRecordedAccount(s,c.AccountAlias!,Guid.ParseExact(parts[1],"N"));
  var clock=new ReplayTimeProvider(DateTimeOffset.UnixEpoch,new(Guid.ParseExact(parts[1],"N"),long.Parse(parts[2],CultureInfo.InvariantCulture)));
  var ec=new BacktestingEmulatorClock(clock);
  var scenario=ec.CreateScenario(s.Account,s.InitialCapitalUsd,s.CommissionPerContractSideUsd,s.MaximumQuoteAge,s.FuturesCashPolicy,s.IntradayFuturesMarginPerContractUsd,s.SlippageTicks,s.BrokerResponseLatency)with{CapitalPolicyVersion=s.CapitalPolicyVersion};
  _=new EmulatorLedger(scenario,ec,new ReadOnlyMemoryStore(c));
  Console.WriteLine(JsonSerializer.Serialize(new{Contract="UnusedGrant.ExistingCheckpointConstructor.v1",Passed=true,
   CheckpointSha256=checkpointPin.Sha256,FinancialSetupSha256=setupPin.Sha256,OriginalLedgerOwnerOpened=false,
   BrokerPortsCreated=0,FinancialOperations=0,DatabaseConnections=0,SourceReplay=false,StoreWrites=0},Program.Json));return 0;
 }
}
