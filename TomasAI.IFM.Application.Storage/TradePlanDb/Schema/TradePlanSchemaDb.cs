using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.SchemaDb;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.TradePlanDb.Schema;

/// <summary>Creates PostgreSQL plan tables, risk scalar columns and ordered history indexes.</summary>
/// <param name="settings">Named PostgreSQL connection settings.</param>
/// <param name="logger">Schema execution diagnostics.</param>
public sealed class TradePlanSchemaDb(IDbConnectionSettings settings, ILogger<DbProvider> logger)
    : SchemaDbContext<TradePlanSchemaDb>(settings[TradePlanDbContext.TradePlanDbConnection], logger)
{
    /// <summary>Gets the trade plan schema for isolated setup and verification.</summary>
    public static string CreateStatement => TradePlanSchemaSql.Create + "\n" + TradePlanSchemaSql.IronCondorExitIntentCreate + "\n" + TradePlanSchemaSql.QuarantineViews;

    static readonly SchemaObjectDefinition[] Objects =
        [new("trade_plan", CreateStatement, TradePlanSchemaSql.Drop),
            new("emulator_scenario_quarantine", TradePlanSchemaSql.QuarantineViews, "SELECT 1;"),
            new("iron_condor_exit_intent", TradePlanSchemaSql.IronCondorExitIntentCreate, "DROP TABLE IF EXISTS trade_plan.iron_condor_exit_intent;")];

    /// <inheritdoc />
    protected override IReadOnlyList<SchemaObjectDefinition> Definitions => Objects;
}
