namespace TomasAI.IFM.Application.Storage;

/// <summary>SQL statements and query templates for SystemAdmin storage.</summary>
public static class SystemAdminDbSql
{
    /// <summary>SQL for clear projection checkpoint.</summary>
    internal const string ClearProjectionCheckpoint =
        """
        DELETE FROM system_admin.database_backup_projection_checkpoint WHERE projector_name = $1;
        """;

    /// <summary>SQL for clear projection receipts.</summary>
    internal const string ClearProjectionReceipts =
        """
        DELETE FROM system_admin.database_backup_projection_receipt WHERE projector_name = $1;
        """;

    /// <summary>SQL for clear projections.</summary>
    internal const string ClearProjections =
        """
        TRUNCATE TABLE
            system_admin.database_recovery_phase,
            system_admin.database_recovery_run_stats,
            system_admin.database_restore_point,
            system_admin.database_artifact_replica,
            system_admin.database_recovery_error,
            system_admin.database_backup_policy,
            system_admin.database_backup_service_health,
            system_admin.database_retention_state,
            system_admin.database_recovery_operation;
        """;

    /// <summary>SQL for enqueue execution intent.</summary>
    internal const string EnqueueExecutionIntent =
        """
        INSERT INTO system_admin.database_backup_execution_outbox(event_id,event_uuid)
        VALUES($1,$2) ON CONFLICT(event_id) DO NOTHING;
        """;

    /// <summary>SQL for get backup phases.</summary>
    internal const string GetBackupPhases =
        """
        WITH page AS (
            SELECT event_revision, observed_utc, phase, outcome, progress_percent
            FROM system_admin.database_recovery_phase
            WHERE operation_id=$1 AND event_revision>$2
            ORDER BY event_revision FETCH first $3 ROWS WITH ties
        )
        SELECT event_revision, observed_utc, phase, outcome,
            GREATEST(MAX(progress_percent) OVER (ORDER BY event_revision),
                (SELECT MAX(progress_percent) FROM system_admin.database_recovery_phase
                 WHERE operation_id=$1 AND event_revision<=$2)) AS progress_percent
        FROM page
        ORDER BY event_revision LIMIT $3;
        """;

    /// <summary>SQL for get backup set operations.</summary>
    internal const string GetBackupSetOperations =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
        progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
        restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
        backup_lineage_json,
        COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                  WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                  FROM system_admin.database_recovery_operation WHERE backup_set_id = $1 ORDER BY operation_id;
        """;

    /// <summary>SQL for get latest restore tested.</summary>
    internal const string GetLatestRestoreTested =
        """
        SELECT restore_point_id, backup_set_id, protection_set_id, source, recovery_point_utc,
        verification_level, verified_utc, restore_tested_utc, eligible, legal_hold, manifest_revision,
        backup_lineage_json
        FROM system_admin.database_restore_point
        WHERE source = $1 AND protection_set_id = $2 AND eligible AND restore_tested_utc IS NOT NULL
        ORDER BY recovery_point_utc DESC LIMIT 1;
        """;

    /// <summary>SQL for get latest verified.</summary>
    internal const string GetLatestVerified =
        """
        SELECT restore_point_id, backup_set_id, protection_set_id, source, recovery_point_utc,
        verification_level, verified_utc, restore_tested_utc, eligible, legal_hold, manifest_revision,
        backup_lineage_json
        FROM system_admin.database_restore_point
        WHERE source = $1 AND protection_set_id = $2 AND eligible AND verified_utc IS NOT NULL
        ORDER BY recovery_point_utc DESC LIMIT 1;
        """;

    /// <summary>SQL for get operation.</summary>
    internal const string GetOperation =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
        progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
        restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
        backup_lineage_json,
        COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                  WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                  FROM system_admin.database_recovery_operation WHERE operation_id = $1;
        """;

    /// <summary>SQL for get policy.</summary>
    internal const string GetPolicy =
        """
        SELECT policy_id, environment_identity, policy_revision, definition_json::text, enforced
        FROM system_admin.database_backup_policy
        WHERE environment_identity = $1 AND policy_id = $2;
        """;

    /// <summary>SQL for get projection checkpoint.</summary>
    internal const string GetProjectionCheckpoint =
        """
        SELECT projector_name, last_event_id, applied_count, updated_utc
        FROM system_admin.database_backup_projection_checkpoint
        WHERE projector_name = $1;
        """;

    /// <summary>SQL for get projection receipt for update.</summary>
    internal const string GetProjectionReceiptForUpdate =
        """
        SELECT event_hash
        FROM system_admin.database_backup_projection_receipt
        WHERE projector_name = $1 AND event_id = $2
        FOR UPDATE;
        """;

    /// <summary>SQL for get protection sets.</summary>
    internal const string GetProtectionSets =
        """
        SELECT protection_set_id, source, MAX(policy_revision)
        FROM system_admin.database_recovery_operation
        WHERE ($1 = 0 OR source = $1)
        GROUP BY protection_set_id, source
        ORDER BY protection_set_id, source;
        """;

    /// <summary>SQL for get restore operation.</summary>
    internal const string GetRestoreOperation =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
        progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
        restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
        backup_lineage_json,
        COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                  WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                  FROM system_admin.database_recovery_operation
                  WHERE operation_id = $1 AND operation_kind IN (3,4,5);
        """;

    /// <summary>SQL for get restore point.</summary>
    internal const string GetRestorePoint =
        """
        SELECT restore_point_id, backup_set_id, protection_set_id, source, recovery_point_utc,
        verification_level, verified_utc, restore_tested_utc, eligible, legal_hold, manifest_revision,
        backup_lineage_json FROM system_admin.database_restore_point WHERE restore_point_id = $1 AND source = $2;
        """;

    /// <summary>SQL for get retention.</summary>
    internal const string GetRetention =
        """
        SELECT plan_id, source, plan_revision, evaluation_boundary_utc, retain_json::text,
               delete_json::text, approved, outcome
        FROM system_admin.database_retention_state
        WHERE ($1 = 0 OR source = $1) AND ($2 IS NULL OR plan_id = $2)
        ORDER BY evaluation_boundary_utc DESC
        LIMIT 1;
        """;

    /// <summary>SQL for get run statistics.</summary>
    internal const string GetRunStatistics =
        """
        SELECT source, statistics_revision, engine, phase, started_utc, completed_utc, elapsed_ticks,
               source_bytes, stored_bytes, transferred_bytes, restored_bytes, artifact_count,
               average_throughput, peak_throughput, retry_count, warning_count,
               achieved_rpo_ticks, achieved_rto_ticks
        FROM system_admin.database_recovery_run_stats
        WHERE operation_id = $1
        ORDER BY statistics_revision, phase, engine;
        """;

    /// <summary>SQL for get service health.</summary>
    internal const string GetServiceHealth =
        """
        SELECT source, host_id, capability_state, ready, last_service_sequence, observed_utc,
               safe_diagnostic_reference
        FROM system_admin.database_backup_service_health
        WHERE environment_identity = $1 AND ($2 = 0 OR source = $2)
        ORDER BY source, host_id;
        """;

    /// <summary>SQL for insert phase.</summary>
    internal const string InsertPhase =
        """
        INSERT INTO system_admin.database_recovery_phase
            (operation_id, phase, event_revision, outcome, progress_percent, observed_utc, host_id, last_event_id,
            last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9)
        ON CONFLICT (operation_id, phase, event_revision) DO NOTHING;
        """;

    /// <summary>SQL for insert projection receipt.</summary>
    internal const string InsertProjectionReceipt =
        """
        INSERT INTO system_admin.database_backup_projection_receipt
            (projector_name, event_id, event_hash, source_event_id, applied_utc)
        VALUES ($1, $2, $3, $4, $5);
        """;

    /// <summary>SQL for insert run statistics.</summary>
    internal const string InsertRunStatistics =
        """
        INSERT INTO system_admin.database_recovery_run_stats
            (operation_id, source, phase, engine, statistics_revision, started_utc, completed_utc,
             elapsed_ticks, source_bytes, stored_bytes, transferred_bytes, restored_bytes,
             artifact_count, average_throughput, peak_throughput, retry_count, warning_count,
             achieved_rpo_ticks, achieved_rto_ticks, host_id, policy_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23)
        ON CONFLICT (operation_id, phase, engine, statistics_revision) DO NOTHING;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations000 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE TRUE AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations001 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE TRUE AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) AND (created_utc, operation_id) < (SELECT created_utc, operation_id FROM system_admin.database_recovery_operation WHERE operation_id = $5) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations010 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE TRUE AND protection_set_id = $2 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations011 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE TRUE AND protection_set_id = $2 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) AND (created_utc, operation_id) < (SELECT created_utc, operation_id FROM system_admin.database_recovery_operation WHERE operation_id = $5) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations100 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE source = $1 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations101 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE source = $1 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) AND (created_utc, operation_id) < (SELECT created_utc, operation_id FROM system_admin.database_recovery_operation WHERE operation_id = $5) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations110 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE source = $1 AND protection_set_id = $2 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>Reads the filtered operation page.</summary>
    internal const string ListOperations111 =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
                progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
                restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
                backup_lineage_json,
                COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                          WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                FROM system_admin.database_recovery_operation
                 WHERE source = $1 AND protection_set_id = $2 AND ($3 IS NULL OR created_utc >= $3) AND ($4 IS NULL OR created_utc <= $4) AND (created_utc, operation_id) < (SELECT created_utc, operation_id FROM system_admin.database_recovery_operation WHERE operation_id = $5) ORDER BY created_utc DESC, operation_id DESC LIMIT $6;
        """;

    /// <summary>SQL for list restore drills.</summary>
    internal const string ListRestoreDrills =
        """
        SELECT operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
        progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
        restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
        backup_lineage_json,
        COALESCE((SELECT engine FROM system_admin.database_recovery_run_stats stats
                  WHERE stats.operation_id = database_recovery_operation.operation_id ORDER BY statistics_revision DESC LIMIT 1), 0) AS engine
                  FROM system_admin.database_recovery_operation
                  WHERE operation_kind = 4 AND ($1 = 0 OR source = $1) ORDER BY created_utc DESC LIMIT $2;
        """;

    /// <summary>SQL for list restore points.</summary>
    internal const string ListRestorePoints =
        """
        SELECT restore_point_id, backup_set_id, protection_set_id, source, recovery_point_utc,
        verification_level, verified_utc, restore_tested_utc, eligible, legal_hold, manifest_revision,
        backup_lineage_json
        FROM system_admin.database_restore_point
        WHERE ($1 = 0 OR source = $1)
          AND ($2 IS NULL OR protection_set_id = $2)
          AND ($3 IS NULL OR recovery_point_utc >= $3)
          AND ($4 IS NULL OR recovery_point_utc <= $4)
          AND ($5 IS NULL OR restore_point_id > $5)
        ORDER BY restore_point_id
        LIMIT $6;
        """;

    /// <summary>SQL for mark execution intent published.</summary>
    internal const string MarkExecutionIntentPublished =
        """
        UPDATE system_admin.database_backup_execution_outbox
        SET published_utc=$1 WHERE event_id=$2 AND event_uuid=$3 AND published_utc IS NULL;
        """;

    /// <summary>SQL for read pending execution intents.</summary>
    internal const string ReadPendingExecutionIntents =
        """
        SELECT n.eventtypename,l.eventversion,l.eventpayload
        FROM system_admin.database_backup_execution_outbox o
        JOIN event_log l ON l.eventversion=o.event_id
        JOIN event_name_id n USING(eventnameid)
        WHERE o.published_utc IS NULL ORDER BY o.event_id LIMIT 100;
        """;

    /// <summary>SQL for upsert artifact replica.</summary>
    internal const string UpsertArtifactReplica =
        """
        INSERT INTO system_admin.database_artifact_replica
            (artifact_replica_id, source, operation_id, artifact_id, engine, replica_state,
             safe_destination_reference, bytes, source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)
        ON CONFLICT (artifact_replica_id, source) DO UPDATE SET
            replica_state = EXCLUDED.replica_state,
            safe_destination_reference = EXCLUDED.safe_destination_reference,
            bytes = COALESCE(EXCLUDED.bytes, system_admin.database_artifact_replica.bytes),
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_artifact_replica.source_revision;
        """;

    /// <summary>SQL for upsert operation.</summary>
    internal const string UpsertOperation =
        """
        INSERT INTO system_admin.database_recovery_operation
            (operation_id, backup_set_id, protection_set_id, source, operation_kind, phase, outcome,
             progress_percent, state_revision, created_utc, completed_utc, safe_diagnostic_reference,
             restore_point_id, restore_class, fresh_target_profile, validation_revision, cutover_state,
             policy_revision, backup_lineage_json, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21)
        ON CONFLICT (operation_id) DO UPDATE SET
            backup_set_id = COALESCE(EXCLUDED.backup_set_id, system_admin.database_recovery_operation.backup_set_id),
            protection_set_id = EXCLUDED.protection_set_id,
            source = EXCLUDED.source,
            operation_kind = EXCLUDED.operation_kind,
            phase = EXCLUDED.phase,
            outcome = EXCLUDED.outcome,
            progress_percent = GREATEST(system_admin.database_recovery_operation.progress_percent, EXCLUDED.progress_percent),
            state_revision = EXCLUDED.state_revision,
            completed_utc = COALESCE(EXCLUDED.completed_utc, system_admin.database_recovery_operation.completed_utc),
            safe_diagnostic_reference = CASE WHEN EXCLUDED.safe_diagnostic_reference = '' THEN system_admin.database_recovery_operation.safe_diagnostic_reference ELSE EXCLUDED.safe_diagnostic_reference END,
            restore_point_id = COALESCE(EXCLUDED.restore_point_id, system_admin.database_recovery_operation.restore_point_id),
            restore_class = CASE WHEN EXCLUDED.restore_class = 0 THEN system_admin.database_recovery_operation.restore_class ELSE EXCLUDED.restore_class END,
            fresh_target_profile = CASE WHEN EXCLUDED.fresh_target_profile = '' THEN system_admin.database_recovery_operation.fresh_target_profile ELSE EXCLUDED.fresh_target_profile END,
            validation_revision = GREATEST(system_admin.database_recovery_operation.validation_revision,
            EXCLUDED.validation_revision),
            cutover_state = CASE WHEN EXCLUDED.cutover_state = 0 THEN system_admin.database_recovery_operation.cutover_state ELSE EXCLUDED.cutover_state END,
            policy_revision = GREATEST(system_admin.database_recovery_operation.policy_revision, EXCLUDED.policy_revision),
            backup_lineage_json = CASE WHEN EXCLUDED.backup_lineage_json = '' THEN system_admin.database_recovery_operation.backup_lineage_json ELSE EXCLUDED.backup_lineage_json END,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.state_revision > system_admin.database_recovery_operation.state_revision;
        """;

    /// <summary>SQL for upsert policy.</summary>
    internal const string UpsertPolicy =
        """
        INSERT INTO system_admin.database_backup_policy
            (environment_identity, policy_id, policy_revision, definition_json, enforced,
             source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4::jsonb,$5,$6,$7,$8)
        ON CONFLICT (environment_identity, policy_id) DO UPDATE SET
            policy_revision = EXCLUDED.policy_revision,
            definition_json = EXCLUDED.definition_json,
            enforced = EXCLUDED.enforced,
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_backup_policy.source_revision;
        """;

    /// <summary>SQL for upsert projection checkpoint.</summary>
    internal const string UpsertProjectionCheckpoint =
        """
        INSERT INTO system_admin.database_backup_projection_checkpoint
            (projector_name, last_event_id, applied_count, updated_utc)
        VALUES ($1, $2, 1, $3)
        ON CONFLICT (projector_name) DO UPDATE SET
            last_event_id = GREATEST(system_admin.database_backup_projection_checkpoint.last_event_id, EXCLUDED.last_event_id),
            applied_count = system_admin.database_backup_projection_checkpoint.applied_count + 1,
            updated_utc = EXCLUDED.updated_utc;
        """;

    /// <summary>SQL for upsert recovery error.</summary>
    internal const string UpsertRecoveryError =
        """
        INSERT INTO system_admin.database_recovery_error
            (operation_id, error_identity, classification, safe_diagnostic_reference, observed_utc,
             occurrence_count, source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,1,$6,$7,$8)
        ON CONFLICT (operation_id, error_identity) DO UPDATE SET
            occurrence_count = system_admin.database_recovery_error.occurrence_count + 1,
            classification = EXCLUDED.classification,
            safe_diagnostic_reference = EXCLUDED.safe_diagnostic_reference,
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_recovery_error.source_revision;
        """;

    /// <summary>SQL for upsert restore point.</summary>
    internal const string UpsertRestorePoint =
        """
        INSERT INTO system_admin.database_restore_point
            (restore_point_id, source, backup_set_id, protection_set_id, recovery_point_utc,
             verification_level, verified_utc, restore_tested_utc, eligible, legal_hold,
             manifest_revision, backup_lineage_json, source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15)
        ON CONFLICT (restore_point_id, source) DO UPDATE SET
            backup_set_id = COALESCE(EXCLUDED.backup_set_id, system_admin.database_restore_point.backup_set_id),
            verification_level = GREATEST(system_admin.database_restore_point.verification_level, EXCLUDED.verification_level),
            verified_utc = COALESCE(EXCLUDED.verified_utc, system_admin.database_restore_point.verified_utc),
            restore_tested_utc = COALESCE(EXCLUDED.restore_tested_utc, system_admin.database_restore_point.restore_tested_utc),
            eligible = EXCLUDED.eligible OR system_admin.database_restore_point.eligible,
            legal_hold = EXCLUDED.legal_hold,
            manifest_revision = GREATEST(system_admin.database_restore_point.manifest_revision, EXCLUDED.manifest_revision),
            backup_lineage_json = CASE WHEN EXCLUDED.backup_lineage_json = '' THEN system_admin.database_restore_point.backup_lineage_json ELSE EXCLUDED.backup_lineage_json END,
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_restore_point.source_revision;
        """;

    /// <summary>SQL for upsert retention.</summary>
    internal const string UpsertRetention =
        """
        INSERT INTO system_admin.database_retention_state
            (plan_id, source, plan_revision, evaluation_boundary_utc, retain_json, delete_json,
             approved, outcome, source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5::jsonb,$6::jsonb,$7,$8,$9,$10,$11)
        ON CONFLICT (plan_id, source) DO UPDATE SET
            plan_revision = EXCLUDED.plan_revision,
            evaluation_boundary_utc = EXCLUDED.evaluation_boundary_utc,
            retain_json = EXCLUDED.retain_json,
            delete_json = EXCLUDED.delete_json,
            approved = EXCLUDED.approved,
            outcome = EXCLUDED.outcome,
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_retention_state.source_revision;
        """;

    /// <summary>SQL for upsert service health.</summary>
    internal const string UpsertServiceHealth =
        """
        INSERT INTO system_admin.database_backup_service_health
            (environment_identity, source, host_id, capability_state, ready, last_service_sequence,
             observed_utc, safe_diagnostic_reference, reconciled, source_revision, last_event_id, last_source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)
        ON CONFLICT (environment_identity, source, host_id) DO UPDATE SET
            capability_state = EXCLUDED.capability_state,
            ready = EXCLUDED.ready,
            last_service_sequence = EXCLUDED.last_service_sequence,
            observed_utc = EXCLUDED.observed_utc,
            safe_diagnostic_reference = EXCLUDED.safe_diagnostic_reference,
            reconciled = EXCLUDED.reconciled OR system_admin.database_backup_service_health.reconciled,
            source_revision = EXCLUDED.source_revision,
            last_event_id = EXCLUDED.last_event_id,
            last_source_event_id = EXCLUDED.last_source_event_id
        WHERE EXCLUDED.source_revision > system_admin.database_backup_service_health.source_revision;
        """;

}
