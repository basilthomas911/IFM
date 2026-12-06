namespace TomasAI.IFM.Application.Storage.MarketDataServiceDb;

/// <summary>SQL statements and query templates for MarketDataService storage.</summary>
public static class MarketDataServiceDbSql
{
    /// <summary>SQL for acknowledge durable outbox.</summary>
    internal const string AcknowledgeDurableOutbox =
        """
        UPDATE market_data_service.stage4_intent_outbox SET delivered_at_utc=COALESCE(delivered_at_utc,$4)
        WHERE scope=$1 AND dataset=$2 AND transition_id=$3;
        """;

    /// <summary>SQL for check durable lease identity.</summary>
    internal const string CheckDurableLeaseIdentity =
        """
        SELECT EXISTS(SELECT 1 FROM market_data_service.stage4_lease_identity
        WHERE scope=$1 AND dataset=$2 AND lease_id IN
          (SELECT jsonb_array_elements_text($3::jsonb)::uuid));
        """;

    /// <summary>SQL for configure durable transaction.</summary>
    internal const string ConfigureDurableTransaction =
        """
        SET LOCAL lock_timeout = '5s';
        SET LOCAL statement_timeout = '10s';
        SET LOCAL idle_in_transaction_session_timeout = '15s';
        """;

    /// <summary>SQL for delete assignment.</summary>
    internal const string DeleteAssignment =
        """
        DELETE
        FROM market_data_service.futures_rollover_contract_assignment WHERE contract_role=$1 AND row_version=$2;
        """;

    /// <summary>SQL for delete observation.</summary>
    internal const string DeleteObservation =
        """
        DELETE FROM market_data_service.watchdog_status_log WHERE watchdog_status_log_id=$1 AND row_version=$2;
        """;

    /// <summary>SQL for delete vx pair.</summary>
    internal const string DeleteVxPair =
        """
        DELETE FROM market_data_service.futures_rollover_contract_assignment
        WHERE (contract_role=$1 AND row_version=$2)
           OR (contract_role=$3 AND row_version=$4);
        """;

    /// <summary>SQL for ensure durable current.</summary>
    internal const string EnsureDurableCurrent =
        """
        INSERT INTO market_data_service.stage4_intent_current(scope,dataset,revision,snapshot)
        VALUES($1,$2,0,$3::jsonb) ON CONFLICT(scope,dataset) DO NOTHING;
        """;

    /// <summary>SQL for get assignment.</summary>
    internal const string GetAssignment =
        """
        SELECT contract_role,root_symbol,contract_id,description,local_symbol,security_type,currency,exchange,multiplier,
            last_trade_date,next_rollover_date,source_contract_hash,row_version,created_on_utc,created_by,updated_on_utc,
            updated_by
        FROM market_data_service.futures_rollover_contract_assignment WHERE contract_role=$1;
        """;

    /// <summary>SQL for get composition route plan.</summary>
    internal const string GetCompositionRoutePlan =
        """
        SELECT payload::text FROM market_data_service.composition_route_plan WHERE plan_id=$1;
        """;

    /// <summary>SQL for get observation.</summary>
    internal const string GetObservation =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE watchdog_status_log_id=$1;
        """;

    /// <summary>SQL for get observation by identity.</summary>
    internal const string GetObservationByIdentity =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE observation_id=$1;
        """;

    /// <summary>SQL for insert assignment.</summary>
    internal const string InsertAssignment =
        """
        INSERT INTO market_data_service.futures_rollover_contract_assignment (contract_role,root_symbol,contract_id,
            description,local_symbol,security_type,currency,exchange,multiplier,last_trade_date,next_rollover_date,
            source_contract_hash,row_version,created_on_utc,created_by,updated_on_utc,updated_by)
        SELECT $1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,1,$13,$14,$15,$16
        WHERE $17=0
        ON CONFLICT DO NOTHING
        RETURNING contract_role,root_symbol,contract_id,description,local_symbol,security_type,currency,exchange,
            multiplier,last_trade_date,next_rollover_date,source_contract_hash,row_version,created_on_utc,created_by,
            updated_on_utc,updated_by;
        """;

    /// <summary>SQL for insert composition route plan.</summary>
    internal const string InsertCompositionRoutePlan =
        """
        INSERT INTO market_data_service.composition_route_plan(plan_id,payload)
        VALUES($1,$2::jsonb) ON CONFLICT(plan_id) DO NOTHING;
        """;

    /// <summary>SQL for insert durable operation.</summary>
    internal const string InsertDurableOperation =
        """
        INSERT INTO market_data_service.stage4_intent_operation
        (scope,dataset,operation_id,request_digest,result,created_at_utc) VALUES($1,$2,$3,$4,$5::jsonb,$6);
        """;

    /// <summary>SQL for insert durable outbox.</summary>
    internal const string InsertDurableOutbox =
        """
        INSERT INTO market_data_service.stage4_intent_outbox
        (scope,dataset,transition_id,operation_id,revision,payload,created_at_utc)
        VALUES($1,$2,$3,$4,$5,$6::jsonb,$7);
        """;

    /// <summary>SQL for insert observation.</summary>
    internal const string InsertObservation =
        """
        INSERT INTO market_data_service.watchdog_status_log
        (watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
         major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
         native_generation,failure_stage,failure_detail,feed_status_details,row_version,created_on_utc,created_by,
            updated_on_utc,updated_by)
        VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16::jsonb,1,$5,$17,$5,$17)
        ON CONFLICT(observation_id) DO NOTHING;
        """;

    /// <summary>SQL for insert recovery log.</summary>
    internal const string InsertRecoveryLog =
        """
        INSERT INTO market_data_service.marketdata_recovery_log
          (record_id,operation_id,sequence,value_date,role,dataset,kind,occurred_at_utc,received_at_utc,payload_digest,
            payload,source_event_id)
        VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)
        ON CONFLICT (record_id) DO UPDATE SET record_id=EXCLUDED.record_id
        WHERE marketdata_recovery_log.payload_digest=EXCLUDED.payload_digest
          AND marketdata_recovery_log.payload=EXCLUDED.payload
        RETURNING record_id;
        """;

    /// <summary>SQL for insert vx pair.</summary>
    internal const string InsertVxPair =
        """
        INSERT INTO market_data_service.futures_rollover_contract_assignment
        (contract_role,root_symbol,contract_id,description,local_symbol,security_type,currency,exchange,multiplier,
            last_trade_date,next_rollover_date,source_contract_hash,row_version,created_on_utc,created_by,updated_on_utc,
            updated_by)
        VALUES
        ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$17+1,$13,$14,$15,$16),
        ($18,$19,$20,$21,$22,$23,$24,$25,$26,$27,$28,$29,$34+1,$30,$31,$32,$33);
        """;

    /// <summary>SQL for list assignments.</summary>
    internal const string ListAssignments =
        """
        SELECT contract_role,root_symbol,contract_id,description,local_symbol,security_type,currency,exchange,multiplier,
            last_trade_date,next_rollover_date,source_contract_hash,row_version,created_on_utc,created_by,updated_on_utc,
            updated_by
        FROM market_data_service.futures_rollover_contract_assignment ORDER BY contract_role;
        """;

    /// <summary>ListDownObservations persistence statement.</summary>
    internal const string ListDownObservations =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE major_status='Down' ORDER BY observed_on_utc DESC LIMIT $1;
        """;

    /// <summary>ListObservations persistence statement.</summary>
    internal const string ListObservations =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log ORDER BY observed_on_utc DESC LIMIT $1;
        """;

    /// <summary>ListObservationsByDate persistence statement.</summary>
    internal const string ListObservationsByDate =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE value_date=$1 ORDER BY observed_on_utc DESC LIMIT $2;
        """;

    /// <summary>ListObservationsByDateAndStatus persistence statement.</summary>
    internal const string ListObservationsByDateAndStatus =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE value_date=$1 AND major_status=$2 ORDER BY observed_on_utc DESC LIMIT $3;
        """;

    /// <summary>ListObservationsByStatus persistence statement.</summary>
    internal const string ListObservationsByStatus =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE major_status=$1 ORDER BY observed_on_utc DESC LIMIT $2;
        """;

    /// <summary>SQL for list open dataset incidents.</summary>
    internal const string ListOpenDatasetIncidents =
        """
        SELECT transition_id,correlation_id,snapshot,row_version
        FROM market_data_service.dataset_incident_current
        WHERE is_open=TRUE ORDER BY dataset;
        """;

    /// <summary>ListResettingObservations persistence statement.</summary>
    internal const string ListResettingObservations =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE major_status='Resetting' ORDER BY observed_on_utc DESC LIMIT $1;
        """;

    /// <summary>ListUpObservations persistence statement.</summary>
    internal const string ListUpObservations =
        """
        SELECT watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version
        FROM market_data_service.watchdog_status_log WHERE major_status='Up' ORDER BY observed_on_utc DESC LIMIT $1;
        """;

    /// <summary>SQL for persist dataset incident.</summary>
    internal const string PersistDatasetIncident =
        """
        WITH history AS (
          INSERT INTO market_data_service.dataset_incident_transition
          (transition_id,incident_id,correlation_id,dataset,value_date,observed_on_utc,is_open,snapshot)
          VALUES($1,$2,$3,$4,$5,$6,$7,$8::jsonb)
          ON CONFLICT(transition_id) DO NOTHING
          RETURNING transition_id
        )
        INSERT INTO market_data_service.dataset_incident_current
        (dataset,value_date,incident_id,transition_id,correlation_id,observed_on_utc,is_open,snapshot,row_version)
        VALUES($4,$5,$2,$1,$3,$6,$7,$8::jsonb,1)
        ON CONFLICT(dataset) DO UPDATE SET value_date=EXCLUDED.value_date,
          incident_id=EXCLUDED.incident_id,transition_id=EXCLUDED.transition_id,
          correlation_id=EXCLUDED.correlation_id,observed_on_utc=EXCLUDED.observed_on_utc,
          is_open=EXCLUDED.is_open,snapshot=EXCLUDED.snapshot,
          row_version=market_data_service.dataset_incident_current.row_version+1
        WHERE EXISTS(SELECT 1 FROM history)
        RETURNING row_version;
        """;

    /// <summary>PersistenceMarketDataServiceDbContextExtensionsStatement1 database operation.</summary>
    internal const string PersistenceMarketDataServiceDbContextExtensionsStatement1 =
        """
        SELECT r.id,COALESCE(w.source_version,0),COALESCE(w.source_event_id,'00000000-0000-0000-0000-000000000000'::uuid),COALESCE(w.fact_digest,'')
        FROM market_data_service.stage4_intent_current c
        CROSS JOIN jsonb_to_recordset($4::jsonb) AS r(id text,owner text)
        LEFT JOIN market_data_service.stage4_authority_watermark w
          ON w.scope=c.scope AND w.dataset=c.dataset AND w.source_id=r.id AND w.owner_digest=r.owner
          AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(c.snapshot->'Authorities') a WHERE a->>'SourceId'=r.id)
        WHERE c.scope=$1 AND c.dataset=$2 AND c.revision=$3;
        """;

    /// <summary>SQL for read durable current.</summary>
    internal const string ReadDurableCurrent =
        """
        SELECT snapshot::text,revision
        FROM market_data_service.stage4_intent_current WHERE scope=$1 AND dataset=$2;
        """;

    /// <summary>SQL for read durable current for update.</summary>
    internal const string ReadDurableCurrentForUpdate =
        """
        SELECT snapshot::text,revision
        FROM market_data_service.stage4_intent_current WHERE scope=$1 AND dataset=$2 FOR UPDATE;
        """;

    /// <summary>SQL for read durable operation.</summary>
    internal const string ReadDurableOperation =
        """
        SELECT request_digest,result::text FROM market_data_service.stage4_intent_operation
        WHERE scope=$1 AND dataset=$2 AND operation_id=$3;
        """;

    /// <summary>SQL for read durable outbox.</summary>
    internal const string ReadDurableOutbox =
        """
        SELECT payload::text FROM market_data_service.stage4_intent_outbox
        WHERE scope=$1 AND dataset=$2 AND delivered_at_utc IS NULL ORDER BY revision LIMIT $3;
        """;

    /// <summary>Reads a compacted source fence, including conflicting reuse of its owner.</summary>
    internal const string ReadDurableWatermark =
        """
        SELECT source_id,source_version,source_event_id,fact_digest,owner_digest
        FROM market_data_service.stage4_authority_watermark
        WHERE scope=$1 AND dataset=$2 AND (source_id=$3 OR owner_digest=$4)
        ORDER BY (source_id=$3) DESC LIMIT 1;
        """;

    /// <summary>ReadRecoveryLogByDataset persistence statement.</summary>
    internal const string ReadRecoveryLogByDataset =
        """
        SELECT payload FROM market_data_service.marketdata_recovery_log WHERE value_date=$1 AND dataset=$2 ORDER BY operation_id,sequence LIMIT $3;
        """;

    /// <summary>ReadRecoveryLogByDatasetAndOperation persistence statement.</summary>
    internal const string ReadRecoveryLogByDatasetAndOperation =
        """
        SELECT payload FROM market_data_service.marketdata_recovery_log WHERE value_date=$1 AND dataset=$2 AND operation_id=$3 ORDER BY operation_id,sequence LIMIT $4;
        """;

    /// <summary>ReadRecoveryLogByDate persistence statement.</summary>
    internal const string ReadRecoveryLogByDate =
        """
        SELECT payload FROM market_data_service.marketdata_recovery_log WHERE value_date=$1 ORDER BY operation_id,sequence LIMIT $2;
        """;

    /// <summary>ReadRecoveryLogByOperation persistence statement.</summary>
    internal const string ReadRecoveryLogByOperation =
        """
        SELECT payload FROM market_data_service.marketdata_recovery_log WHERE value_date=$1 AND operation_id=$2 ORDER BY operation_id,sequence LIMIT $3;
        """;

    /// <summary>SQL for reserve durable lease identity.</summary>
    internal const string ReserveDurableLeaseIdentity =
        """
        INSERT INTO market_data_service.stage4_lease_identity
        (scope,dataset,lease_id,source_id,owner_digest,lease_digest,created_revision)
        VALUES($1,$2,$3,$4,$5,$6,$7);
        """;

    /// <summary>SQL for retire durable lease identity.</summary>
    internal const string RetireDurableLeaseIdentity =
        """
        UPDATE market_data_service.stage4_lease_identity SET released_revision=$3
        WHERE scope=$1 AND dataset=$2 AND released_revision IS NULL AND lease_id IN
          (SELECT jsonb_array_elements_text($4::jsonb)::uuid);
        """;

    /// <summary>SQL for update assignment.</summary>
    internal const string UpdateAssignment =
        """
        UPDATE market_data_service.futures_rollover_contract_assignment SET
        root_symbol=$2,contract_id=$3,description=$4,local_symbol=$5,security_type=$6,currency=$7,
        exchange=$8,multiplier=$9,last_trade_date=$10,next_rollover_date=$11,source_contract_hash=$12,
        row_version=row_version+1,updated_on_utc=$15,updated_by=$16
        WHERE contract_role=$1 AND row_version=$17
        RETURNING contract_role,root_symbol,contract_id,description,local_symbol,security_type,currency,exchange,
            multiplier,last_trade_date,next_rollover_date,source_contract_hash,row_version,created_on_utc,created_by,
            updated_on_utc,updated_by;
        """;

    /// <summary>SQL for update durable current.</summary>
    internal const string UpdateDurableCurrent =
        """
        UPDATE market_data_service.stage4_intent_current
        SET revision=$3,snapshot=$4::jsonb WHERE scope=$1 AND dataset=$2 AND revision=$5;
        """;

    /// <summary>SQL for update durable watermark.</summary>
    internal const string UpdateDurableWatermark =
        """
        INSERT INTO market_data_service.stage4_authority_watermark
        (scope,dataset,source_id,source_version,source_event_id,fact_digest,owner_digest)
        VALUES($1,$2,$3,$4,$5,$6,$7)
        ON CONFLICT(scope,dataset,source_id) DO UPDATE SET
          source_version=EXCLUDED.source_version,source_event_id=EXCLUDED.source_event_id,
          fact_digest=EXCLUDED.fact_digest,owner_digest=EXCLUDED.owner_digest;
        """;

    /// <summary>SQL for update observation.</summary>
    internal const string UpdateObservation =
        """
        UPDATE market_data_service.watchdog_status_log SET correlation_id=$3,value_date=$4,observed_on_utc=$5,
        operation_reason=$6,major_status=$7,display_health=$8,core_contracts_ready=$9,recovery_attempt=$10,
        native_backend=$11,native_abi_version=$12,native_generation=$13,failure_stage=$14,failure_detail=$15,
        feed_status_details=$16::jsonb,row_version=row_version+1,updated_on_utc=now(),updated_by=$18
        WHERE watchdog_status_log_id=$1 AND observation_id=$2 AND row_version=$17
        RETURNING watchdog_status_log_id,observation_id,correlation_id,value_date,observed_on_utc,operation_reason,
            major_status,display_health,core_contracts_ready,recovery_attempt,native_backend,native_abi_version,
            native_generation,failure_stage,failure_detail,feed_status_details,row_version;
        """;

}
