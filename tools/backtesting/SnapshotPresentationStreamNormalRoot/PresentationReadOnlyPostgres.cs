using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
/// <summary>Additional role restriction over the genuine normal transaction owner. No alternate SQL implementation.</summary>
public sealed class PresentationReadOnlyPostgres(IPostgresEventTransaction actual):IPostgresEventTransaction
{
 long reads,writes;public long ReadOnlyCalls=>Interlocked.Read(ref reads);public long DeniedWriteAttempts=>Interlocked.Read(ref writes);
 public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default){Interlocked.Increment(ref writes);throw new UnauthorizedAccessException("PRESENTATION.ROOT.WRITE_TRANSACTION_DENIED");}
 public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default){Interlocked.Increment(ref writes);throw new UnauthorizedAccessException("PRESENTATION.ROOT.WRITE_TRANSACTION_DENIED");}
 public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default){Interlocked.Increment(ref reads);return actual.ExecuteReadOnlySnapshotAsync(work,token);}
}
