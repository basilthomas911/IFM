namespace TomasAI.IFM.Application.Storage.TradeDb;

public static class TradeDbWorkflowRuntimeSql
{
    // Shared only by source writes and their outcome reconciliation, outside decision execution.
    public const string LockDecisionStream = "SELECT pg_advisory_xact_lock(hashtextextended($1, 711371));";
    public const string ReadDecisionOutcome = "SELECT statepayload FROM trade.intrinsic_time_strategy_workflow WHERE workflowid=$1;";
    // The decision runtime consumes the schema-2 view contract. Legacy schema-1
    // projections (including pre-runtime fixture payloads) are not decision state.
    public const string ReadActiveDecisionRecoveryPage = """
        SELECT workflowid,statepayload FROM trade.intrinsic_time_strategy_workflow
        WHERE status='Running' AND stateschemaversion=2 AND workflowid>$1 ORDER BY workflowid LIMIT 64;
        """;
}
