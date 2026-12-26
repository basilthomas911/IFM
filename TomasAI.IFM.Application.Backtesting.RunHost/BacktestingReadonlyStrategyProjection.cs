using System.Globalization;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.ViewModels;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

public sealed record BacktestingReadonlyScope(int PortfolioId,int FundId,string Family)
{
    public string QueueKey
    {
        get
        {
            if(PortfolioId<=0||FundId<=0||Family!="Future")throw new ArgumentException("An exact ES/Daily Futures Portfolio/Fund scope is required.");
            return FormattableString.Invariant($"~{PortfolioId}~{FundId}~{Family}");
        }
    }
}
public sealed record BacktestingStrategyCursor(DateTime BeforeAtUtc,long BeforeSequence,Guid BeforeWorkflowId);
public sealed record BacktestingStrategyActor(string Name,string Value,string State);
public sealed record BacktestingStrategyRow(string Id,uint Action,
    [property:JsonPropertyName("trigger_identity")]string TriggerIdentity,
    [property:JsonPropertyName("occurred_on")]string OccurredOn,string Signal,string Trend,
    [property:JsonPropertyName("futures_price")]string FuturesPrice,string Outcome,
    [property:JsonPropertyName("end_state")]string EndState,BacktestingStrategyActor[] Actors,
    [property:JsonPropertyName("legacy_unassigned")]bool LegacyUnassigned,long Revision);
public sealed record BacktestingStrategyPage(BacktestingStrategyRow[] Rows,BacktestingStrategyCursor? NextCursor,bool HasMore,FuturesItiSignalV2ReadModel[] Signals);
public sealed record BacktestingStrategyNode(string Id,string Label,BacktestingStrategyProperty[] Properties,BacktestingStrategyNode[] Children);
public sealed record BacktestingStrategyProperty(string Name,string Value);

/// <summary>Uses the same committed queue and grid/detail projections as normal
/// Strategy Updates. It executes no actor requests or strategy calculations.</summary>
public static class BacktestingReadonlyStrategyProjection
{
    public const uint SelectActionBase=0xBA000000;
    static readonly string[] Stages=["RD","MC","TS","OC","RM"];
    static readonly TimeZoneInfo Eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static async Task<BacktestingStrategyPage> ReadAsync(ITradeDbReadContext store,BacktestingReadonlyScope scope,
        string contract,DateOnly date,DateTime fromUtc,DateTime throughUtc,int pageSize,BacktestingStrategyCursor? cursor,CancellationToken token)
    {
        if(pageSize is <1 or >128||fromUtc.Kind!=DateTimeKind.Utc||throughUtc.Kind!=DateTimeKind.Utc||fromUtc>throughUtc
            ||contract is not {Length:10}||!contract.StartsWith("ES",StringComparison.Ordinal))throw new ArgumentException("Invalid bounded ES/Daily observation page.");
        if(cursor is not null&&(cursor.BeforeAtUtc.Kind!=DateTimeKind.Utc||cursor.BeforeSequence<0||cursor.BeforeWorkflowId==Guid.Empty))
            throw new ArgumentException("An exact native UUID and UTC strategy cursor are required.");
        var queue=await store.ReadStrategyUpdatesQueueAsync(contract,TimeFrameType.Daily.ToString(),scope.QueueKey,fromUtc,throughUtc,
            cursor?.BeforeAtUtc??DateTime.SpecifyKind(DateTime.MaxValue,DateTimeKind.Utc),cursor?.BeforeSequence??long.MaxValue,
            cursor?.BeforeWorkflowId??Guid.Empty,pageSize+1,token).ConfigureAwait(false);
        if(queue.Count>pageSize+1)throw new InvalidDataException("BACKTEST.OBSERVER.QUEUE_BOUND_EXCEEDED");
        var selected=queue.Take(pageSize).ToArray();var rows=new BacktestingStrategyRow[selected.Length];var signals=new FuturesItiSignalV2ReadModel?[selected.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0,selected.Length),new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=token},async(index,ct)=>
        {
            var source=selected[index];
            var row=await store.GetIntrinsicTimeStrategyUpdatesGridRowAsync(new(source.WorkflowId),ct).ConfigureAwait(false);
            if(row is null||row.WorkflowId.Value!=source.WorkflowId||row.WorkflowRevision<source.Revision)
                throw new InvalidDataException("BACKTEST.OBSERVER.WORKFLOW_PROJECTION_PENDING");
            if(row.Signal is not null&&(row.Signal.ContractId!=contract||row.Signal.ValueDate!=date||row.Signal.TimePeriod!=TimeFrameType.Daily))
                throw new InvalidDataException("BACKTEST.OBSERVER.WORKFLOW_SCOPE_MISMATCH");
            rows[index]=Project(row,checked(SelectActionBase+(uint)index),source.LegacyUnassigned);
            signals[index]=row.Signal;
        }).ConfigureAwait(false);
        var more=queue.Count>pageSize;var last=selected.LastOrDefault();
        return new(rows,more&&last is not null?new(last.OrderAtUtc,last.Sequence,last.WorkflowId):null,more,signals.OfType<FuturesItiSignalV2ReadModel>().ToArray());
    }

    public static BacktestingStrategyRow Project(IntrinsicTimeStrategyUpdatesGridRow row,uint action,bool legacy=false)
    {
        var local=TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(row.OccurredAtUtc,DateTimeKind.Utc),Eastern);
        var end=row.EndState ?? (row.Status=="Started"?"In Progress":row.Outcome switch{"Completed"=>"Completed (submission unconfirmed)","NoTrade"=>"No Trade","PipelineFailed"=>"Pipeline Failed","TimedOut"=>"Timed Out","Cancelled"=>"Cancelled","ConsistencyFault"=>"Consistency Fault",_=>row.Outcome});
        List<BacktestingStrategyActor> actors=[];
        for(var index=0;index<Math.Min(Stages.Length,row.Stages.Length);index++)
        {
            var stage=row.Stages[index];if(stage.Processing=="NotStarted")continue;
            var state=(stage.Processing,stage.Continuation) switch
            {
                ("Processing",_)=>"Processing",("Completed","Proceed")=>"Continued",
                ("Completed","Stop") when row.Outcome=="NoTrade"=>"No Trade",
                ("Completed","Stop") when row.Outcome=="Completed"&&end is "Submission accepted" or "Entry committed"=>"Continued",
                ("Completed","Stop")=>"Stopped",("Completed",_)=>"Processing",("Failed",_)=>"Failed",("TimedOut",_)=>"Timed Out",("Cancelled",_)=>"Cancelled",_=>"Stopped"
            };
            if(index==4&&row.Status=="Completed"&&end is "Submission unconfirmed" or "Completed (submission unconfirmed)" or "Entry commitment unconfirmed" or "Entry commitment pending")state="Stopped";
            actors.Add(new(Stages[index],stage.ReasonSentence??stage.ErrorMessage??"",state));
            if(state is not ("Processing" or "Continued"))break;
        }
        return new(row.WorkflowId.Value.ToString("D"),action,row.Signal is null?"":SignalIdentity(row.Signal),local.ToString("dd-MMM-yyyy hh:mm:ss.fff tt",CultureInfo.InvariantCulture),
            row.Signal?.IntrinsicTimeMode.ToString()??"Unavailable",row.Signal?.IntrinsicTimeTrend.ToString()??"Unavailable",
            row.Signal?.IntrinsicPrice.ToString("F2",CultureInfo.InvariantCulture)??"Unavailable",row.Outcome,end,actors.ToArray(),legacy,row.WorkflowRevision);
    }

    public static string SignalIdentity(FuturesItiSignalV2ReadModel signal)=>FormattableString.Invariant($"{signal.ContractId}/{signal.ValueDate:yyyyMMdd}/{signal.TimePeriod}/{signal.SequenceId}");

    public static BacktestingStrategyNode[] Details(IntrinsicTimeStrategyWorkflowView view)
    {
        StrategyWorkflowStageState[] states=[view.RegimeDiscovery,view.MarketCondition,view.TradeSelection,view.OrderComposition,view.RiskManagement];
        return [new(view.WorkflowId.Value.ToString("D"),"ES / Daily workflow",
            [new("Workflow",view.WorkflowId.Value.ToString("D")),new("Revision",view.WorkflowRevision.ToString(CultureInfo.InvariantCulture)),new("Status",view.Status.ToString()),new("Outcome",view.Outcome.ToString()),new("Stop reason",view.StopReasonCode),new("Fund",view.FundId.ToString(CultureInfo.InvariantCulture))],
            states.Select((state,index)=>new BacktestingStrategyNode($"{view.WorkflowId.Value:D}/{Stages[index]}",Stages[index],
                [new("Processing",state.ProcessingStatus.ToString()),new("Continuation",state.ContinuationDecision.ToString()),new("Reason",state.ReasonSentence??""),new("Failure",state.Failure?.ErrorMessage??"")],[])).ToArray())];
    }
}
