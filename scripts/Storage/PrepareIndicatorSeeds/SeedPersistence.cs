using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.Composition;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

sealed record PersistenceResult(string? Database,int ExistingPreserved,int MissingBefore,int WritesAttempted,int VerifiedAfter);
static class SeedPersistence
{
    public static async Task<PersistenceResult> RunAsync(FuturesTradeSessionBarReadModel[] bars,string version,IMarketSessionCalendar calendar,string connection,bool apply,CancellationToken token)
    {
        var database=new Npgsql.NpgsqlConnectionStringBuilder(connection).Database;
        var resolver=new OfflineResolver(ApplicationStorageConnections.CreatePostgres(connection),calendar);
        var store=(IMarketDataDbContext)resolver.Resolve<MarketDataDbContext>();
        var missing=0;var preserved=0;var attempted=0;var verified=0;
        foreach(var group in bars.GroupBy(b=>new{b.ContractId,b.TimeFrame,b.ValueDate}))
        {
            var values=group.ToArray();var ends=values.Select(b=>b.IntervalEndUtc).ToArray();
            var existing=await store.GetQualifiedIndicatorSeedBarsAsync(group.Key.ContractId,group.Key.TimeFrame,group.Key.ValueDate,ends,version,token);
            if(existing.GroupBy(b=>b.IntervalEndUtc).Any(g=>g.Count()!=1))throw new InvalidDataException("Existing qualified seed selection is ambiguous.");
            var retained=existing.Select(b=>b.IntervalEndUtc).ToHashSet();
            var absent=values.Where(b=>!retained.Contains(b.IntervalEndUtc)).ToArray();missing+=absent.Length;preserved+=existing.Count;
            if(apply&&absent.Length!=0){await store.StoreQualifiedIndicatorSeedBarsAsync(version,absent,token);attempted+=absent.Length;}
            if(apply)
            {
                var after=await store.GetQualifiedIndicatorSeedBarsAsync(group.Key.ContractId,group.Key.TimeFrame,group.Key.ValueDate,ends,version,token);
                if(after.Count!=values.Length||after.Any(b=>!b.IsComplete||!b.IsValid))throw new InvalidDataException("Normal seed persistence did not verify all requested windows.");
                verified+=after.Count;
            }
        }
        return new(database,preserved,missing,attempted,verified);
    }
}
sealed class OfflineResolver(IDbConnectionSettings settings,IMarketSessionCalendar calendar):IDbContextResolver
{
    MarketDataDbContext? market;
    public IObjectRepository<TRepo> Resolve<TRepo>() where TRepo:IObjectRepository
        =>typeof(TRepo)==typeof(MarketDataDbContext)?(IObjectRepository<TRepo>)(object)(market??=new(settings,new DbContextFactory(this),new NoSequences(),NullLogger<DbProvider>.Instance,sessionCalendar:calendar))
            :throw new NotSupportedException("Offline seed preparation cannot resolve "+typeof(TRepo).Name);
}
sealed class NoSequences:TomasAI.IFM.Framework.SequenceId.ISequenceIdGenerator
{
    public ValueTask<long> GetSequenceIdAsync(TomasAI.IFM.Shared.Identity.SequenceName name,CancellationToken token=default)=>throw new NotSupportedException("Seed preparation cannot allocate business IDs.");
    public ValueTask<long> GetHighWatermarkAsync(TomasAI.IFM.Shared.Identity.SequenceName name,CancellationToken token=default)=>throw new NotSupportedException();
}
