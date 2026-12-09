using Microsoft.Extensions.Logging;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Framework.Storage.SchemaDb;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.BacktestingDb.Schema;

/// <summary>Additively creates the control schema, with no run-reset drop operation.</summary>
/// <param name="settings">Dedicated control-store connection.</param>
/// <param name="logger">Schema diagnostics.</param>
[ExplicitRepositoryRegistration]
public sealed class BacktestingSchemaDb(IDbConnectionSettings settings, ILogger<DbProvider> logger)
    : SchemaDbContext<BacktestingSchemaDb>(settings.BacktestingControlConnection(), logger)
{
    static readonly SchemaObjectDefinition[] Objects = [new("backtesting_control", BacktestingSchemaSql.Create, BacktestingSchemaSql.Drop)];
    protected override IReadOnlyList<SchemaObjectDefinition> Definitions => Objects;
}
