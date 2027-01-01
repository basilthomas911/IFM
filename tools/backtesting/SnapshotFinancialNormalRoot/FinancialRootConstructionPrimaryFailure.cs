using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNormalRoot;

internal static class FinancialRootConstructionPrimaryFailure
{
    internal static void Preserve(string mutable,string stage,Exception primary)
    {
        try
        {
            var path=Path.Combine(mutable,"financial-root-construction-primary-failure.json");if(File.Exists(path))return;
            static string B(string? value,int maximum)=>value is null?"":value[..Math.Min(value.Length,maximum)];
            var chain=new List<object>();for(var error=primary;error is not null&&chain.Count<8;error=error.InnerException)chain.Add(new{Type=error.GetType().FullName,Message=B(error.Message,4096),Stack=B(error.StackTrace,8192)});
            WorkerV2Files.WriteImmutable(path,new{Contract="FinancialRootConstructionPrimaryFailure.v1",Stage=stage,Chain=chain.ToArray(),CapturedBeforeCleanup=true});
        }
        catch(Exception evidenceFailure){primary.Data["RootPrimaryEvidenceFailure"]=evidenceFailure.ToString();}
    }
}
