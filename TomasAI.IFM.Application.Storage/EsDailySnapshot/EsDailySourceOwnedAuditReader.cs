using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
/// <summary>Queries the same source-owned database/readonly transaction family as audit projection writes.</summary>
public sealed class EsDailySourceOwnedAuditReader(IPostgresEventTransaction sourceOwner,EsDailySnapshotQueries queries)
{
    public Task<IReadOnlyList<EsDailySignalAuditRow>> ForTriggerAsync(string environmentNamespace,string scope,Guid trigger,CancellationToken token=default)=>sourceOwner.ExecuteReadOnlySnapshotAsync((transaction,cancellation)=>queries.ForTriggerAsync(transaction,environmentNamespace,scope,trigger,token:cancellation),token);
    public Task<IReadOnlyList<EsDailySignalAuditRow>> ForSessionAsync(string environmentNamespace,string scope,string contract,DateOnly valueDate,string afterEvaluationId="",long? fromEventNs=null,long? throughEventNs=null,int limit=100,CancellationToken token=default)=>sourceOwner.ExecuteReadOnlySnapshotAsync((transaction,cancellation)=>queries.ForSessionAsync(transaction,environmentNamespace,scope,contract,valueDate,afterEvaluationId,fromEventNs,throughEventNs,limit,cancellation),token);
}
