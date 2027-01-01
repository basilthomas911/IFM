using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.Trading;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.TradeBroker;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.OrderExecution;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.BrokerAccount;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;

public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 sealed class DeferredRunServices:IServiceProvider
 {
  IServiceProvider? services;
  public void Bind(IServiceProvider value)
  {if(Interlocked.CompareExchange(ref services,value,null) is not null)throw new InvalidOperationException("BACKTEST.RESIDENT.PROVIDER_ALREADY_BOUND");}
  public object? GetService(Type type)=>(Volatile.Read(ref services)??throw new InvalidOperationException("BACKTEST.RESIDENT.PROVIDER_NOT_READY")).GetService(type);
 }
 async Task<Allocation> AllocateResidentStateAsync(ResidentApplication app,BacktestingPreparedResidentContext prepared,
  BacktestingResidentRunContext run,CancellationToken token)
 {
  if(run.RunId==Guid.Empty||run.SourceEpoch==Guid.Empty||run.PreparedSessionId!=prepared.PreparedSessionId||
   prepared.SessionDate!=input.Deployment.Request.SessionId.Date||run.ConfigurationRevision!=prepared.Revision)
   throw new InvalidDataException("BACKTEST.RESIDENT.EXACT_PREPARED_RUN_REQUIRED");
  var state=new Allocation(run){Application=app,PreparedHash=prepared.PayloadSha256,RunServices=new()};
  if(!app.Allocations.TryAdd(run.RunId,state))throw new InvalidOperationException("BACKTEST.RESIDENT.RUN_ID_REUSED");
  try
  {
   seedReceipt!.Require(input,run.RunId);
   var cfg=await prepareRunConfiguration!(run,token).ConfigureAwait(false);state.Configuration=cfg;
   var target=new Npgsql.NpgsqlConnectionStringBuilder(cfg["Storage:PostgresConnection"]);
   if(target.Database!="ifm_ram_"+run.RunId.ToString("N")||
    cfg.GetValueOrDefault("Backtesting:Financial:Lifetime")!="ResidentApplication"||
    Guid.Parse(cfg["Backtesting:Financial:ResidentGroupId"]!)!=app.Id)
    throw new InvalidDataException("BACKTEST.RESIDENT.EXACT_DATA_SNAPSHOT_REQUIRED");
   InitializeResidentData(app,state,prepared,cfg);
   return state;
  }
  catch(Exception error){state.Failure=error.GetType().Name;throw new BacktestingResidentFinancialScopeCreationFailure("BACKTEST.RESIDENT.DATA_ALLOCATION_RETAINED",state,error);}
 }
}
