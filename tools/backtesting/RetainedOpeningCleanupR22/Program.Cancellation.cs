using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using Ifm.ResidentPendingOpeningRecovery;
namespace Ifm.R22RetainedOpeningCleanup;
public static partial class Program
{
 static ITradeBroker Broker(Facts f,ReplayTimeProvider clock,IEmulatorLedgerStore store)
 {
  var s=f.Settings;var ec=new BacktestingEmulatorClock(clock);
  var scenario=ec.CreateScenario(s.Account,s.InitialCapitalUsd,s.CommissionPerContractSideUsd,s.MaximumQuoteAge,s.FuturesCashPolicy,s.IntradayFuturesMarginPerContractUsd,s.SlippageTicks,s.BrokerResponseLatency)with{CapitalPolicyVersion=s.CapitalPolicyVersion};
  scenario=s.BindResearchCosts(scenario);var ledger=new EmulatorLedger(scenario,ec,store);
  return new InteractiveBrokersEmulatorTradeBroker(new EmulatedOrderExecutionBroker(ledger),new EmulatedBrokerAccount(ledger),NullLogger.Instance,clock);
 }
 static async Task<object> ReadOnlyCoverage(Facts f,CancellationToken token)
 {
  var clock=new ReplayTimeProvider(new DateTimeOffset(f.Cancellation.BusinessUtc),new(ExactRun,1));
  var store=new InMemoryEmulatorLedgerStore();store.Save(f.Checkpoint);var broker=Broker(f,clock,store);
  var ownership=await broker.ReadSubmissionOwnershipAsync(token);var coverage=await broker.ReadSubmissionCoverageAsync(1,128,token);
  if(!ownership.ExclusiveOwnerActive||ownership.OwnerEpoch!=1||coverage.Orders.Length!=1||coverage.Account.Positions.Length!=0||coverage.Account.CashBalance!=100000||coverage.Orders[0].Filled||coverage.Orders[0].Cancelled)throw new InvalidDataException("R22_OPENING.PINNED_COVERAGE_NOT_CANCEL_ONLY");
  _=Read(f.Input.Ledger);
  return new{Origin="Pinned committed checkpoint clone; not live broker RPC",Ownership=ownership,Coverage=coverage,OriginalLedgerOwnerAcquired=false,OriginalResourcesMutated=false};
 }
 static async Task<int> CancelAsync(Facts f,bool mirror,CancellationToken token)
 {
  var i=f.Input;var connection=f.OriginalConnection;
  if(mirror)
  {
   if(i.MirrorId is null||i.MirrorId==Guid.Empty||i.MirrorDatabase!="ifm_cancel_mirror_"+i.MirrorId.Value.ToString("N"))throw new InvalidDataException("R22_OPENING.FRESH_MIRROR_REQUIRED");
   connection=Connection(connection,i.MirrorDatabase).ConnectionString;
   if(await DatabaseIdentity(connection,token)!=i.MirrorDatabase+"|"+f.Role+"|IFM.PendingOpeningMirror/"+i.MirrorId.Value.ToString("N"))throw new InvalidDataException("R22_OPENING.MIRROR_MARKER_REQUIRED");
  }
  Directory.CreateDirectory(i.OutputDirectory);var ledger=i.Ledger.Path;
  if(mirror){ledger=Path.Combine(i.OutputDirectory,"emulator-ledger.json");File.Copy(i.Ledger.Path,ledger,false);}
  try
  {
   var clock=new ReplayTimeProvider(new DateTimeOffset(f.Cancellation.BusinessUtc),new(ExactRun,1));
   var barrier=new ReplayCausalBarrier(clock.Identity);var work=new ReplayCausalWorkRegistry(clock,barrier);work.RequireFrames();var root=barrier.BeginFrame(clock.Identity,1);using var frame=work.EnterRoot(root);
   var tx=new PostgresEventTransaction(ApplicationStorageConnections.CreatePostgres(connection),timeProvider:clock);
   using var store=new FileEmulatorLedgerStore(ledger);var broker=Broker(f,clock,store);
   async Task Evidence(string name,object value,CancellationToken ct)=>await Write(i.OutputDirectory,name,value);
   var result=await PendingOpeningCancellation.RunAsync(f.Cancellation,f.Settings,tx,clock,broker,Evidence,token);
   if(mirror)_=Read(i.Ledger);
   await Write(i.OutputDirectory,mirror?"mirror-result.json":"retained-result.json",new{Contract=mirror?"R22.PendingOpening.MirrorProof.v1":"R22.PendingOpening.RetainedProof.v1",Qualified=true,i.OriginalRunId,i.MirrorId,OriginalLedgerSha256=i.Ledger.Sha256,Accounting=f.Settings.FuturesCashPolicy,Margin=f.Settings.IntradayFuturesMarginPerContractUsd,OriginalResourcesMutated=!mirror,Result=result,StrategyReplay=false,OriginalFailedStrategyRunRemainsFailed=true,FullCrashRecoveryQualified=false});
   root.CompleteAfterDurableEffectsRegistered();await barrier.WaitForQuiescenceAsync(token);return 0;
  }
  catch(Exception error){await Write(i.OutputDirectory,"failure.json",new{Qualified=false,FailureType=error.GetType().FullName,Reason=error.Message,ResourcesRetained=true,OriginalResourcesMutated=!mirror,FullCrashRecoveryQualified=false});return 2;}
 }
}
