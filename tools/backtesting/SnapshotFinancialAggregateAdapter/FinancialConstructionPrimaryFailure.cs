using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialAggregateAdapter;

public static class FinancialConstructionPrimaryFailure
{
    public static object Capture(Exception error)
    {
        static string Bound(string? text,int maximum)=>text is null?"":text[..Math.Min(text.Length,maximum)];
        var chain=new List<object>();
        for(var current=error;current is not null&&chain.Count<8;current=current.InnerException)
            chain.Add(new{Type=current.GetType().FullName,Message=Bound(current.Message,4096),Stack=Bound(current.StackTrace,8192)});
        return new{Contract="FinancialConstructionPrimaryFailure.v1",Chain=chain.ToArray(),CapturedBeforeCleanup=true};
    }
}
