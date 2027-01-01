using System.Globalization;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
namespace Ifm.SnapshotFinancialComposition;

/// <summary>Adapts the one actual financial clock to the existing emulator scheduling contract.
/// Control generation is explicitly supplied; it is never derived from the GUID clock generation.</summary>
public sealed class SnapshotFinancialEmulatorClock:IBacktestingBrokerResponseScheduler,IBacktestingOrderExpiryScheduler
{
 public SnapshotFinancialClock BusinessClock{get;}
 public Guid RunId{get;}public long RunGeneration{get;}
 public string IsolationScope=>"backtesting/"+RunId.ToString("N")+"/"+RunGeneration.ToString(CultureInfo.InvariantCulture);
 public DateTime UtcNow=>BusinessClock.GetUtcNow().UtcDateTime;
 public SnapshotFinancialEmulatorClock(SnapshotFinancialClock clock,Guid runId,long controlGeneration,Guid clockGeneration)
 {
  if(clock.RunId!=runId||clock.Generation!=clockGeneration||runId==Guid.Empty||clockGeneration==Guid.Empty||controlGeneration<=0)
   throw new InvalidDataException("FINANCIAL.EMULATOR.EXACT_CLOCK_AND_CONTROL_IDENTITIES_REQUIRED");
  BusinessClock=clock;RunId=runId;RunGeneration=controlGeneration;
 }
 public void ScheduleBrokerResponse(Guid operationId,DateTime dueAtUtc,Action execute)=>Schedule(operationId,dueAtUtc,execute,true);
 public void ScheduleOrderExpiry(Guid expiryId,DateTime dueAtUtc,Action execute)=>Schedule(expiryId,dueAtUtc,execute,false);
 void Schedule(Guid id,DateTime at,Action execute,bool requireCurrentFrame)
 {
  ArgumentNullException.ThrowIfNull(execute);
  if(id==Guid.Empty||at.Kind!=DateTimeKind.Utc||at<=UtcNow||requireCurrentFrame&&BusinessClock.ReplayFrameId is null)
   throw new InvalidDataException("FINANCIAL.EMULATOR.ACTUAL_FUTURE_CALLBACK_REQUIRED");
  IDisposable? timer=null;
  timer=BusinessClock.Schedule("SnapshotFinancial.Emulator/"+id.ToString("N"),at-UtcNow,Timeout.InfiniteTimeSpan,_=>
  {
   try
   {
    if(BusinessClock.ReplayFrameId is null)throw new InvalidOperationException("FINANCIAL.EMULATOR.ACTUAL_DUE_FRAME_REQUIRED");
    execute();return ValueTask.CompletedTask;
   }
   finally{timer?.Dispose();}
  });
 }
 public EmulatorScenario CreateScenario(FinancialEmulatorRecipe recipe)
 {
  recipe.Validate();
  if(recipe.RunId!=RunId||recipe.ControlGeneration!=RunGeneration)throw new InvalidDataException("FINANCIAL.EMULATOR.RECIPE_OWNER_MISMATCH");
  return new(recipe.AccountAlias,recipe.Currency,recipe.StartingCash,recipe.PerLegCommission,
   TimeSpan.FromTicks(recipe.MaximumQuoteAgeTicks),recipe.MaximumStrategyUnitsPerFill,Faults:null,
   IsolationScope:IsolationScope,RequirePublishedMarketQuotes:true,FuturesCashPolicy:recipe.FuturesCashPolicy,
   IntradayFuturesMarginPerContractUsd:recipe.IntradayFuturesMarginPerContractUsd,ReplaySlippageTicks:recipe.SlippageTicks,
   ReplayBrokerResponseLatency:TimeSpan.FromTicks(recipe.BrokerResponseLatencyTicks));
 }
}
/// <summary>Explicit immutable modeled execution inputs. No economic value is inferred from a missing field.</summary>
public sealed record FinancialEmulatorRecipe(int Version,string Contract,Guid RunId,long ControlGeneration,string AccountAlias,
 string Currency,decimal StartingCash,decimal PerLegCommission,long MaximumQuoteAgeTicks,int MaximumStrategyUnitsPerFill,
 string FuturesCashPolicy,decimal? IntradayFuturesMarginPerContractUsd,int SlippageTicks,long BrokerResponseLatencyTicks)
{
 public void Validate()
 {
  if(Version!=1||Contract!="SnapshotFinancialEmulator.v1"||RunId==Guid.Empty||ControlGeneration<=0||string.IsNullOrWhiteSpace(AccountAlias)||
   Currency!="USD"||StartingCash<0||PerLegCommission<0||MaximumQuoteAgeTicks<=0||MaximumStrategyUnitsPerFill<=0||
   FuturesCashPolicy!=EmulatorFuturesCashPolicies.IntradayEsVariationMargin||IntradayFuturesMarginPerContractUsd is not >0||
   SlippageTicks is <0 or >1000||BrokerResponseLatencyTicks<0||BrokerResponseLatencyTicks>TimeSpan.TicksPerMinute)
   throw new InvalidDataException("FINANCIAL.EMULATOR.EXPLICIT_OWNED_FUTURES_RECIPE_REQUIRED");
 }
}
