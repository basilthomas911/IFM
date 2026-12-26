using TomasAI.IFM.Application.Storage.TradeDb;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>A happy lifecycle cannot hide unrelated red workflow rows behind a successful financial result.</summary>
public static class ReplayHappyWorkflowQualification
{
    public static async Task<object> VerifyAsync(ITradeDbReadContext store,BacktestingReadonlyScope scope,string contract,
        DateOnly date,DateTime fromUtc,DateTime throughUtc,CancellationToken token)
    {
        var rows=new List<BacktestingStrategyRow>();BacktestingStrategyCursor? cursor=null;
        do {
            var page=await BacktestingReadonlyStrategyProjection.ReadAsync(store,scope,contract,date,fromUtc,throughUtc,128,cursor,token);
            rows.AddRange(page.Rows);cursor=page.NextCursor;
            if(rows.Count>4096)throw new InvalidDataException("BACKTEST.HAPPY.WORKFLOW_BOUND_EXCEEDED");
            if(!page.HasMore)break;
            if(cursor is null)throw new InvalidDataException("BACKTEST.HAPPY.WORKFLOW_CURSOR_MISSING");
        }while(true);
        if(rows.Count==0 || !rows.Any(x=>x.EndState=="Approved") || rows.Any(x=>x.EndState is not ("Approved" or "No Trade") ||
            x.Actors.Any(actor=>actor.State is not ("Continued" or "No Trade")) ||
            x.EndState=="No Trade" && (x.Actors.Length==0 || string.IsNullOrWhiteSpace(x.Actors[^1].Value))))
            throw new InvalidDataException("BACKTEST.HAPPY.INVALID_WORKFLOW_END_STATE");
        return new { Version=1,Passed=true,Rows=rows.Count,Approved=rows.Count(x=>x.EndState=="Approved"),
            ExplainedNoTrade=rows.Count(x=>x.EndState=="No Trade"),UnexpectedFailures=0,
            Workflows=rows.Select(x=>new {x.Id,x.EndState,x.Actors}) };
    }
}
