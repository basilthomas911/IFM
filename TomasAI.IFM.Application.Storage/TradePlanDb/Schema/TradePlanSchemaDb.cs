using Microsoft.Extensions.Logging;
using TomasAI.IFM.Framework.Storage.SchemaDb;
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
    /// <summary>Provides the checked-in exit-intent schema for isolated persistence fixtures and schema tooling.</summary>
    public static string IronCondorExitIntentCreateStatement => TradePlanSchemaSql.IronCondorExitIntentCreate;

    /// <summary>Gets the trade plan schema for isolated setup and verification.</summary>
    public static string CreateStatement => TradePlanSchemaSql.Create + "\n" + TradePlanSchemaSql.IronCondorExitIntentCreate + "\n" + TradePlanSchemaSql.QuarantineViews;

    static readonly SchemaObjectDefinition[] Objects =
        [new("trade_plan", CreateStatement, TradePlanSchemaSql.Drop),
            new("emulator_scenario_quarantine", TradePlanSchemaSql.QuarantineViews, TradePlanSchemaSql.PersistenceTradePlanSchemaDbStatement1),
            new("iron_condor_exit_intent", TradePlanSchemaSql.IronCondorExitIntentCreate, TradePlanSchemaSql.PersistenceTradePlanSchemaDbStatement2)];

    /// <inheritdoc />
    protected override IReadOnlyList<SchemaObjectDefinition> Definitions => Objects;
}
