using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Storage.EventSourceDb;

namespace Ifm.SnapshotFinancialPostgres;

public sealed partial class FinancialEstablishedPostgres
{
    static void RequireNotReadOnlyCleanupWrite()
    {if(NormalEffectAccess.OriginalReadOnlyCleanupActive)throw new InvalidOperationException("FINANCIAL.DB.CLEANUP_READONLY_SOURCE_REQUIRED");}

    /// <summary>Normal read stores use this adapter only under the original registered cleanup work.</summary>
    public IPostgresEventTransaction CreateReadOnlyCleanupQueries(IReadOnlyDictionary<string,string> canonicalQueries)
    {
        RequireReadOnlyCleanupOwner();ArgumentNullException.ThrowIfNull(canonicalQueries);
        return new ReadOnlyCleanupQueries(this,new Dictionary<string,string>(canonicalQueries,StringComparer.Ordinal));
    }
    void RequireReadOnlyCleanupOwner()
    {
        RequireVerified();if(!gate.IsOriginalPretradeCleanupScope)throw new InvalidOperationException("FINANCIAL.DB.ORIGINAL_PRETRADE_CLEANUP_SCOPE_REQUIRED");
        owner.Check();owner.CleanupToken.ThrowIfCancellationRequested();
    }
    Task<T> ReadCleanupSnapshotAsync<T>(IReadOnlyDictionary<string,string> queries,Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token)
    {
        RequireReadOnlyCleanupOwner();var target=request.Validate();
        var route=$"postgres://{request.PostgresHost}:{request.PostgresPort}/{target.PostgresDatabase}/{target.RuntimePrincipal}";
        return gate.ExecuteAsync(ct=>NormalEffectAccess.RunOriginalPostgresReadOnlyCleanupAsync(request.RunId,request.Generation,request.RequestSha256,route,queries,RequireReadOnlyCleanupOwner,
            ()=>pool.ExecuteReadOnlySnapshotAsync(work,ct)),token);
    }
    sealed class ReadOnlyCleanupQueries(FinancialEstablishedPostgres original,IReadOnlyDictionary<string,string> queries):IPostgresEventTransaction
    {
        public Task<T> ExecuteOnceAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
            =>throw new InvalidOperationException("FINANCIAL.DB.CLEANUP_BUSINESS_WRITE_FORBIDDEN");
        public Task<T> ExecuteAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
            =>original.ReadCleanupSnapshotAsync(queries,work,token);
        public Task<T> ExecuteReadOnlySnapshotAsync<T>(Func<EnlistedEventTransaction,CancellationToken,Task<T>> work,CancellationToken token=default)
            =>original.ReadCleanupSnapshotAsync(queries,work,token);
    }
}
