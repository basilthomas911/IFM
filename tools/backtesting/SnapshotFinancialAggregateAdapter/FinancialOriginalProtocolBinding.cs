using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialAggregateAdapter;
/// <summary>One original global binding owner. Exact-control users borrow without reinstalling or releasing it.</summary>
internal sealed class FinancialOriginalProtocolBinding:IAsyncDisposable,IDisposable
{
 readonly IWorkerEpochProtocol original;readonly IDisposable? owned;bool released;
 public bool OwnsGlobalBinding=>owned is not null;
 FinancialOriginalProtocolBinding(IWorkerEpochProtocol original,IDisposable? owned){this.original=original;this.owned=owned;}
 internal static FinancialOriginalProtocolBinding Acquire(IWorkerEpochProtocol original)
 {
  ArgumentNullException.ThrowIfNull(original);var current=WorkerEpochProtocolScope.Current;
  if(current is null)return new(original,WorkerEpochProtocolScope.Install(original));
  if(!ReferenceEquals(current,original))throw new InvalidOperationException("FINANCIAL.PROTOCOL.EXACT_ORIGINAL_CONTROL_REQUIRED");
  return new(original,null);
 }
 internal static FinancialOriginalProtocolBinding BorrowExisting(IWorkerEpochProtocol original)
 {ArgumentNullException.ThrowIfNull(original);if(!ReferenceEquals(WorkerEpochProtocolScope.Current,original))throw new InvalidOperationException("FINANCIAL.PROTOCOL.EXACT_EXISTING_CONTROL_REQUIRED");return new(original,null);}
 public void RequireOriginal(){if(released||!ReferenceEquals(WorkerEpochProtocolScope.Current,original))throw new InvalidOperationException("FINANCIAL.PROTOCOL.ORIGINAL_BINDING_NOT_HELD");}
 public void Dispose(){if(released)return;RequireOriginal();owned?.Dispose();released=true;}
 public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}
}
