using System.Security.Cryptography;
using System.Text;
namespace TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
public static class WorkerV2OperationIds
{
    public static Guid Replay(Guid startOperationId)=>For(startOperationId,"Replay");
    public static Guid For(Guid startOperationId,string kind)
    {if(startOperationId==Guid.Empty||string.IsNullOrWhiteSpace(kind))throw new ArgumentException("Worker operation identity required.");return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("IFM.Backtesting.WorkerV2:"+startOperationId.ToString("N")+":"+kind)).AsSpan(0,16));}
}
