namespace TomasAI.IFM.Application.Storage.BacktestingDb;

/// <summary>Bound control-receipt queries and revision-fenced writes.</summary>
public static class BacktestingDbSql
{
    /// <summary>Fences acceptance against the exact committed terminal predecessor and target.</summary>
    internal const string AcceptCurrent =
        """
        INSERT INTO backtesting_control.current_run AS current(slot,run_id)
        SELECT 1,$1::uuid
        WHERE ($2::uuid IS NULL AND NOT EXISTS(SELECT 1 FROM backtesting_control.current_run WHERE slot=1))
            OR EXISTS(SELECT 1 FROM backtesting_control.current_run p JOIN backtesting_control.run r ON r.run_id=p.run_id
                WHERE p.slot=1 AND p.run_id=$2::uuid AND r.target_hash=$3
                    AND r.stage IN ('Stopped','Completed','Failed'))
        ON CONFLICT(slot) DO UPDATE SET run_id=EXCLUDED.run_id WHERE current.run_id=$2::uuid;
        """;
    /// <summary>Reads the sole nonterminal operational receipt.</summary>
    internal const string Active =
        """
        SELECT payload FROM backtesting_control.run WHERE stage NOT IN ('Stopped','Completed','Failed');
        """;
    /// <summary>Reads one coherent current receipt, independently of physical timestamp ordering.</summary>
    internal const string Current =
        """
        SELECT r.payload FROM backtesting_control.current_run p JOIN backtesting_control.run r ON r.run_id=p.run_id WHERE p.slot=1;
        """;
    /// <summary>Resolves an accepted operation without launching it again.</summary>
    internal const string Operation =
        """
        SELECT payload FROM backtesting_control.run WHERE operation_id=$1;
        """;
    /// <summary>Enlists the current pointer with its authoritative receipt; contains no financial state.</summary>
    internal const string PointCurrent =
        """
        INSERT INTO backtesting_control.current_run(slot,run_id) VALUES(1,$1) ON CONFLICT(slot) DO UPDATE SET run_id=EXCLUDED.run_id;
        """;
    /// <summary>Reads one operational receipt by its run identity.</summary>
    internal const string Run =
        """
        SELECT payload FROM backtesting_control.run WHERE run_id=$1;
        """;
    /// <summary>Writes the next revision without changing the immutable target/request identity.</summary>
    internal const string Upsert =
        """
        INSERT INTO backtesting_control.run AS current
            (run_id,operation_id,generation,revision,stage,request_hash,infrastructure_instance,target_hash,payload,evidence_hash)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
        ON CONFLICT(run_id) DO UPDATE SET revision=EXCLUDED.revision,stage=EXCLUDED.stage,payload=EXCLUDED.payload,evidence_hash=EXCLUDED.evidence_hash
        WHERE current.revision=EXCLUDED.revision-1
            AND current.operation_id=EXCLUDED.operation_id AND current.generation=EXCLUDED.generation
            AND current.request_hash=EXCLUDED.request_hash AND current.infrastructure_instance=EXCLUDED.infrastructure_instance
            AND current.target_hash=EXCLUDED.target_hash;
        """;
}
