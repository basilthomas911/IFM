using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Resident.Runner;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using TomasAI.IFM.Domain.Portfolio.Financial.Repository;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 static async Task<int> ProfitAsync(CancellationToken token)
 {
  var (prepared,run,setup)=LoadRun();
  var recipe=new BacktestingResidentFinancialSetup(true,setup.FinancialSettings,Host:setup);
  var creator=new BacktestingPreparedRamNormalGraphCreator(setup,executionReleased:true);
  financialEntered=true;
  var owned=await creator.CreateOwnedGraphAsync(prepared,run,recipe,token);var graph=owned.Graph;
  var runner=new BacktestingTypedPreparedWorkflowRunner(prepared);
  var scope=new BacktestingResidentFinancialScope(run,runner,graph.Financial,graph.Source,graph.Owner,graph.Limits);
  retainedOwner=scope;
  var began=System.Diagnostics.Stopwatch.GetTimestamp();
  var result=await scope.RunAsync(token);
  await scope.CompleteAsync(token);
  if(!scope.FinancialStatus.ReleaseQualified)throw new InvalidOperationException("RAM.PROFIT.ACTUAL_FINANCIAL_JOIN_REQUIRED");
  var actual=await CaptureCompletedAsync(owned,run,setup,token);
  Write("profit-calculation.json",result);Write("profit-financial-readback.json",actual);
  SaveRuntimeResults((RuntimeResults)run.Results!,run.MaximumResultBytes);
  await scope.DisposeAsync();financialEntered=false;retainedOwner=null;
  Write("profit-result.json",new{Contract="RAM.MorningBullProfitLifecycle.v1",Qualified=true,run.RunId,run.SourceEpoch,
   FinancialStatus=scope.FinancialStatus,ElapsedMilliseconds=System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds,
   StrategyReplay=false,SourceJournalProfileSelected=false,FullCrashRecoveryQualified=false,DevelopmentStarted=false,Access=access!.Snapshot()});
  return 0;
 }
 static async Task<object> CaptureCompletedAsync(BacktestingPreparedRamQualificationGraph graph,BacktestingResidentRunContext run,BacktestingPreparedFinancialHostSetup setup,CancellationToken token)
 {
  // The normal Paper owner's evidence already carries original financial events, broker coverage,
  // exact monitoring state and actual retirement. Resolve through graph's real initialized owner.
  var paper=graph.Paper;
  var evidence=paper.ReplayEvidence??throw new InvalidOperationException("Actual normal owner evidence required.");
  if(!evidence.Retired||evidence.RamSource?.RunId!=run.RunId||evidence.Broker.Orders.Length!=2||
   evidence.Broker.Orders.Any(o=>!o.Filled||o.Cancelled)||evidence.Broker.Account.Positions.Any(p=>p.SignedQuantity!=0))
   throw new InvalidOperationException("RAM.PROFIT.ACTUAL_MATCHED_ROUND_TRIP_REQUIRED");
  var transactions=graph.Get<IPostgresEventTransaction>();
  var queries=new FinancialQueryStore(transactions,timeProvider:graph.Clock);
  var date=evidence.Session.Date;var readScope=new FinancialReadScope{PortfolioId=evidence.Grant.PortfolioId,FundId=evidence.Grant.FundId,Access=new("RamProfitReadback",["LedgerRead"],[evidence.Grant.PortfolioId])};
  var financial=await queries.ReadObserverSnapshotAsync(readScope,new(date,date),token);
  var trial=await queries.ReadAsync(readScope with{FundId=null},new GetTrialBalanceRequest(),token);
  var capacity=await queries.ReadAsync(readScope with{FundId=null},new GetCapacityUsageRequest(),token);
  if(financial.Value is null||trial.Value is null||capacity.Value is null||!trial.Value.Balanced||
   financial.Value.Balances.AvailableCash!=evidence.Broker.Account.CashBalance||financial.Value.Balances.PendingWithdrawals!=0||
   capacity.Value.Scopes.Any(c=>c.Held!=0||c.Working!=0||c.Position!=0)||evidence.Broker.Account.CashBalance<=setup.FinancialSettings.InitialCapitalUsd)
   throw new InvalidOperationException("RAM.PROFIT.NORMAL_DURABILITY_AND_POSITIVE_PNL_REQUIRED");
  return new{Evidence=evidence,Financial=financial,Trial=trial,Capacity=capacity,ActualNetProfit=evidence.Broker.Account.CashBalance-setup.FinancialSettings.InitialCapitalUsd};
 }
 public sealed class RuntimeResults:IBacktestingRuntimeResultSink
 {
  public readonly List<BacktestingResidentRuntimeBatch> Batches=[];long bytes;
  public void PublishRuntime(BacktestingResidentRuntimeBatch batch)
  {
   lock(Batches)
   {
    var replace=batch.Sequence>=1&&batch.Sequence<=Batches.Count;
    var previous=replace?Batches[checked((int)batch.Sequence-1)]:null;
    if(previous is not null&&(previous.Result.FinancialHandoff?.Phase!="Pending"||batch.Result.FinancialHandoff is null||batch.Result.FinancialHandoff.Phase=="Pending"||!ReferenceEquals(previous.Result.Group,batch.Result.Group)||previous.Result.DeclaredBytes!=batch.Result.DeclaredBytes||previous.Result.DecisionCount!=batch.Result.DecisionCount||previous.Result.Decisions.Zip(batch.Result.Decisions).Any(pair=>!ReferenceEquals(pair.First,pair.Second))))
     throw new InvalidDataException("RAM.RESULT_REPLACEMENT_INVALID");
    if(batch.Result.FinancialHandoff is{} handoff&&handoff.GroupId!=batch.Result.Group.GroupId)throw new InvalidDataException("RAM.RESULT_HANDOFF_SCOPE_INVALID");
    var retainedBefore=bytes-(previous?.Result.ReservedBytes??0);
    if(batch.Result.ReservedBytes<=0||batch.Result.ReservedBytes>67108864-retainedBefore||!replace&&batch.Sequence!=Batches.Count+1)throw new InvalidDataException("RAM.RESULT_BOUND");
    if(replace)Batches[checked((int)batch.Sequence-1)]=batch;else Batches.Add(batch);
    bytes=checked(retainedBefore+batch.Result.ReservedBytes);
   }
  }
  public void Publish(BacktestingResidentResultBatch batch)=>throw new InvalidOperationException("Encoded legacy runner is not selected.");
 }
 public static BacktestingResidentResultBatch ExportRuntimeBatch(BacktestingResidentRuntimeBatch batch)
 {
  var routing=batch.Result.Group.Routing is{} route?TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing.EsDailyRoutingObservation.Capture(batch.Result.Group.GroupId,batch.Result.Group.Trigger,route):null;
  if(batch.Result.Group.Routing is{IsSelected:false})return new(batch.Sequence,[],[]){DecisionSequenceVersion=EsDailyProcessedDecisionSequence.Version,Routing=routing};
  var wire=EsDailyRuntimeWireMaterializer.Materialize(batch.Result,new(128,1048576,100000),batch.PayloadMaterializer);
  return new(batch.Sequence,wire.Snapshots,wire.Decisions){FinancialHandoff=wire.FinancialHandoff,DecisionSequenceVersion=EsDailyProcessedDecisionSequence.Version,Routing=routing};
 }
 static void SaveRuntimeResults(RuntimeResults results,long limit)
 {
  var path=Path.Combine(invocation.OutputDirectory,"workflow-results.json");
  NormalEffectAccess.Run("owned-file",path,"write",()=>{
   using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);using var bounded=new LimitedWrite(file,limit);using var writer=new Utf8JsonWriter(bounded);
   writer.WriteStartArray();foreach(var batch in results.Batches){JsonSerializer.Serialize(writer,ExportRuntimeBatch(batch),EsDailySnapshotJson.CreateOptions());writer.Flush();}writer.WriteEndArray();writer.Flush();file.Flush(true);
  });
 }
 sealed class LimitedWrite(Stream actual,long maximum):Stream
 {
  long bytes;public override void Write(byte[] b,int o,int n)=>Write(b.AsSpan(o,n));public override void Write(ReadOnlySpan<byte> data){if(data.Length>maximum-bytes)throw new InvalidDataException("RAM.RESULT_EXPORT_BOUND");actual.Write(data);bytes+=data.Length;}
  public override bool CanWrite=>true;public override bool CanRead=>false;public override bool CanSeek=>false;public override long Length=>bytes;public override long Position{get=>bytes;set=>throw new NotSupportedException();}public override void Flush()=>actual.Flush();public override int Read(byte[] b,int o,int n)=>throw new NotSupportedException();public override long Seek(long p,SeekOrigin o)=>throw new NotSupportedException();public override void SetLength(long l)=>throw new NotSupportedException();
 }
}
