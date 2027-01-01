using Microsoft.Extensions.Logging;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.SchemaDb;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
namespace TomasAI.IFM.Application.Storage.EsDailySnapshot;
/// <summary>Explicit candidate migration owner. Registration/application is a separately qualified composition step.</summary>
public sealed class EsDailySnapshotSchemaDb(IDbConnectionSettings settings,ILogger<DbProvider> logger):SchemaDbContext<EsDailySnapshotSchemaDb>(settings[EventSourceActorDbContext.EventSourceActorDbConnection],logger)
{
    public static string CreateStatement=>EsDailySnapshotSchema.Create();
    protected override IReadOnlyList<SchemaObjectDefinition> Definitions=>[new("es_daily_strategy_snapshot",CreateStatement,"")];
}
