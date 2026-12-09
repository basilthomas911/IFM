namespace TomasAI.IFM.Application.Storage.BacktestingDb.Schema;

/// <summary>Control schema creation and an explicitly forbidden drop operation.</summary>
public static class BacktestingSchemaSql
{
    /// <summary>Creates minimal operational receipts and single-active-run constraints.</summary>
    internal const string Create =
        """
        CREATE SCHEMA IF NOT EXISTS backtesting_control;
        CREATE TABLE IF NOT EXISTS backtesting_control.run (
            run_id uuid PRIMARY KEY,
            operation_id uuid NOT NULL UNIQUE,
            generation bigint NOT NULL CHECK(generation>0),
            revision bigint NOT NULL CHECK(revision>0),
            stage text NOT NULL CHECK(stage IN ('Accepted','Quiesced','Reset','Prepared','Replaying','Stopping','Stopped','Completed','Failed')),
            request_hash text NOT NULL,
            infrastructure_instance text NOT NULL,
            target_hash text NOT NULL,
            payload bytea NOT NULL
        );
        ALTER TABLE backtesting_control.run ADD COLUMN IF NOT EXISTS evidence_hash text NOT NULL DEFAULT '';
        CREATE UNIQUE INDEX IF NOT EXISTS one_active_backtesting_run ON backtesting_control.run ((1))
            WHERE stage NOT IN ('Stopped','Completed','Failed');
        CREATE TABLE IF NOT EXISTS backtesting_control.current_run (
            slot integer PRIMARY KEY CHECK(slot=1),
            run_id uuid NOT NULL REFERENCES backtesting_control.run(run_id)
        );
        """;
    /// <summary>Refuses attempts to include the control plane in a run reset.</summary>
    internal const string Drop =
        """
        DO $$ BEGIN RAISE EXCEPTION 'BACKTEST.CONTROL.STORE_EXCLUDED_FROM_RESET'; END $$;
        """;
}
