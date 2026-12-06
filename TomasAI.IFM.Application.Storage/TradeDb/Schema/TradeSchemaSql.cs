namespace TomasAI.IFM.Application.Storage.TradeDb.Schema;

/// <summary>Contains PostgreSQL schema statements for TradeDb.</summary>
public static class TradeSchemaSql
{
    /// <summary>Creates the trade, execution, position and strategy projection schema.</summary>
    internal const string CreateTradeTables =
        """
        CREATE TABLE IF NOT EXISTS trade.broker_account_read_model (
            account_alias text,
            revision bigint,
            account_definition bytea,
            PRIMARY KEY (account_alias, revision)

            );

        CREATE INDEX IF NOT EXISTS broker_account_read_model_ordered ON trade.broker_account_read_model (account_alias, revision DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_order (
            portfolioId int,
            fundId int,
            orderId int,
            revision int,
            status text,
            valueDate date,
            updatedAtUtc timestamptz,
            definitionHash text,
            payload bytea,
            PRIMARY KEY (portfolioId, fundId, orderId, revision)

            );

        CREATE INDEX IF NOT EXISTS trade_order_ordered ON trade.trade_order (portfolioId, fundId, orderId DESC, revision DESC);
        CREATE INDEX IF NOT EXISTS trade_order_fills_page_ordered ON trade.trade_order (portfolioId, fundId, valueDate, orderId, revision DESC);

        CREATE TABLE IF NOT EXISTS trade.order_execution (
            portfolioId int,
            fundId int,
            orderId int,
            executionAttemptId uuid,
            status text,
            startedAtUtc timestamptz,
            completedAtUtc timestamptz,
            payload bytea,
            PRIMARY KEY (portfolioId, fundId, orderId, executionAttemptId)

            );

        CREATE TABLE IF NOT EXISTS trade.order_execution_fill (
            executionAttemptId uuid,
            executionFillId uuid,
            componentId uuid,
            tradeLegId uuid,
            contractId text,
            filledAtUtc timestamptz,
            payload bytea,
            PRIMARY KEY (executionAttemptId, filledAtUtc, executionFillId)

            );

        CREATE TABLE IF NOT EXISTS trade.established_trade (
            portfolioId int,
            fundId int,
            orderId int,
            tradeId int,
            assetFamily text,
            strategyKind text,
            establishedAtUtc timestamptz,
            evidenceRevision int,
            payload bytea,
            PRIMARY KEY (portfolioId, fundId, orderId, tradeId)

            );

        CREATE TABLE IF NOT EXISTS trade.established_trade_history (
            portfolioId int,
            fundId int,
            strategyKind text,
            establishedAtUtc timestamptz,
            orderId int,
            tradeId int,
            evidenceRevision int,
            payload bytea,
            PRIMARY KEY (portfolioId, fundId, strategyKind, establishedAtUtc, orderId, tradeId, evidenceRevision)

            );

        CREATE INDEX IF NOT EXISTS established_trade_history_ordered ON trade.established_trade_history (portfolioId, fundId, strategyKind, establishedAtUtc DESC, orderId ASC, tradeId ASC, evidenceRevision DESC);

        CREATE TABLE IF NOT EXISTS trade.strategy_position_current (
            portfolioId int,
            fundId int,
            orderId int,
            tradeId int,
            positionId uuid,
            strategyKind text,
            positionSequence bigint,
            routeGeneration bigint,
            isOpen boolean,
            asOfUtc timestamptz,
            payload bytea,
            PRIMARY KEY (portfolioId, fundId, orderId, tradeId, positionId)

            );

        CREATE INDEX IF NOT EXISTS strategy_position_current_open_eod
            ON trade.strategy_position_current(portfolioId,fundId,orderId,tradeId,positionId) WHERE isOpen;

        CREATE TABLE IF NOT EXISTS trade.strategy_position_history (
            positionId uuid,
            asOfUtc timestamptz,
            positionSequence bigint,
            phase text,
            payload bytea,
            PRIMARY KEY (positionId, asOfUtc, positionSequence)

            );

        CREATE INDEX IF NOT EXISTS strategy_position_history_ordered ON trade.strategy_position_history (positionId, asOfUtc DESC, positionSequence DESC);

        CREATE TABLE IF NOT EXISTS trade.open_position_route (
            contractId text,
            portfolioId int,
            fundId int,
            orderId int,
            tradeId int,
            positionId uuid,
            tradeLegId uuid,
            tradeType text,
            generation bigint,
            PRIMARY KEY (contractId, positionId, tradeLegId)

            );

        CREATE TABLE IF NOT EXISTS trade.open_position_route_recovery (
            shard smallint,
            positionId uuid,
            tradeLegId uuid,
            contractId text,
            portfolioId int,
            fundId int,
            orderId int,
            tradeId int,
            tradeType text,
            generation bigint,
            PRIMARY KEY (shard, positionId, tradeLegId)

            );

        CREATE TABLE IF NOT EXISTS trade.risk_management_invocation (
            workflow_id uuid,
            invocation_id uuid,
            revision bigint,
            payload bytea,
            content_hash text,
            PRIMARY KEY (workflow_id,invocation_id,revision)

            );

        CREATE INDEX IF NOT EXISTS risk_management_invocation_ordered ON trade.risk_management_invocation (workflow_id, invocation_id, revision DESC);

        CREATE TABLE IF NOT EXISTS trade.risk_management_completion (
            workflow_id uuid NOT NULL,
            invocation_id uuid NOT NULL,
            source_event_id bigint NOT NULL CHECK(source_event_id > 0),
            payload bytea NOT NULL,
            content_hash text NOT NULL,
            PRIMARY KEY (workflow_id, invocation_id)

            );

        CREATE TABLE IF NOT EXISTS trade.risk_management_history (
            portfolio_id int,
            fund_id int,
            value_date date,
            evaluated_at_utc timestamptz,
            invocation_id uuid,
            revision bigint,
            payload bytea,
            PRIMARY KEY (portfolio_id,fund_id,value_date,evaluated_at_utc,invocation_id)

            );

        CREATE INDEX IF NOT EXISTS risk_management_history_ordered ON trade.risk_management_history (portfolio_id, fund_id, value_date, evaluated_at_utc DESC, invocation_id ASC);

        CREATE TABLE IF NOT EXISTS trade.order_composition_invocation (
            workflow_id uuid,
            invocation_id uuid,
            result_hash text,
            input_hash text,
            payload bytea,
            PRIMARY KEY (workflow_id,invocation_id)

            );

        CREATE TABLE IF NOT EXISTS trade.order_composition_history (
            portfolio_id int,
            fund_id int,
            value_date date,
            evaluated_at_utc timestamptz,
            invocation_id uuid,
            workflow_id uuid,
            event_id uuid,
            target_horizon smallint,
            outcome smallint,
            reason_code text,
            result_id uuid,
            result_hash text,
            PRIMARY KEY (portfolio_id,fund_id,value_date,evaluated_at_utc,invocation_id)

            );

        CREATE INDEX IF NOT EXISTS order_composition_history_ordered ON trade.order_composition_history (portfolio_id, fund_id, value_date, evaluated_at_utc DESC, invocation_id ASC);

        CREATE TABLE IF NOT EXISTS trade.option_leg (
            orderId int,
            tradeId int,
            contractId text,
            quantity int,
            strikePrice numeric,
            optionLegType text,
            optionLegAction text,
            createdOn timestamptz,
            createdBy text,
            updatedOn timestamptz,
            updatedBy text,
            PRIMARY KEY (tradeId, orderId, contractId)

            );

        CREATE TABLE IF NOT EXISTS trade.option_leg_data (
            orderId int,
            tradeId int,
            valueDate date,
            tradeType text,
            daysToExpiry int,
            tradeStatus text,
            optionLegId text,
            bidPrice numeric,
            askPrice numeric,
            impliedVolatility double precision,
            delta double precision,
            gamma double precision,
            theta double precision,
            vega double precision,
            rho double precision,
            createdOn timestamptz,
            createdBy text,
            updatedOn timestamptz,
            updatedBy text,
            PRIMARY KEY (orderId, tradeId, valueDate, tradeType, daysToExpiry, tradeStatus, optionLegId)

            );

        CREATE INDEX IF NOT EXISTS option_leg_data_ordered ON trade.option_leg_data (orderId, tradeId desc, valueDate desc, tradeType desc, daysToExpiry desc, tradeStatus asc, optionLegId asc);

        CREATE TABLE IF NOT EXISTS trade.option_trade (
            orderId int,
            tradeId int,
            tradeStrategy text,
            tradeDate date,
            maturityDate date,
            tradeType text,
            tradeState text,
            tradeAction text,
            underlyingContractId text,
            underlyingAssetType text,
            isPrimaryTrade boolean,
            isHedgeTrade boolean,
            createdOn timestamptz,
            createdBy text,
            updatedOn timestamptz,
            updatedBy text,
            PRIMARY KEY (orderId, tradeId)

            );

        CREATE INDEX IF NOT EXISTS option_trade_ordered ON trade.option_trade (orderId, tradeId desc);

        CREATE TABLE IF NOT EXISTS trade.option_trade_spread_bar_data (
            orderId int,
            tradeId int,
            valueDate date,
            tradeType text,
            barDate timestamptz,
            lossLimit numeric,
            winLimit numeric,
            forwardSpread numeric,
            netSpread numeric,
            PRIMARY KEY (orderId, tradeId, valueDate, tradeType, barDate)

            );

        CREATE INDEX IF NOT EXISTS option_trade_spread_bar_data_ordered ON trade.option_trade_spread_bar_data (orderId, tradeid desc, valueDate desc, tradeType asc, barDate desc);

        CREATE TABLE IF NOT EXISTS trade.option_trade_spread_data (
            orderId int,
            tradeId int,
            valueDate date,
            tradeType text,
            sequenceId bigint,
            lossLimit numeric,
            winLimit numeric,
            forwardSpread numeric,
            netSpread numeric,
            createdOn timestamptz,
            createdBy text,
            PRIMARY KEY (orderId, tradeId, valueDate, tradeType, sequenceId)

            );

        CREATE INDEX IF NOT EXISTS option_trade_spread_data_ordered ON trade.option_trade_spread_data (orderId, tradeId DESC, valueDate DESC, tradeType ASC, sequenceId DESC);

        CREATE INDEX IF NOT EXISTS order_composition_history_keyset ON trade.order_composition_history(portfolio_id,fund_id,value_date,evaluated_at_utc DESC,workflow_id DESC,invocation_id DESC);
        CREATE TABLE IF NOT EXISTS trade.regime_discovery_invocation (
            workflow_id uuid,
            command_id uuid,
            source_event_id uuid NOT NULL,
            source_payload bytea NOT NULL,
            PRIMARY KEY (workflow_id, command_id)

            );
        CREATE TABLE IF NOT EXISTS trade.regime_discovery (
            workflowId uuid PRIMARY KEY,
            workflowEntityId text,
            inputWorkflowRevision bigint,
            commandId uuid,
            sourceEventId uuid,
            sourceEventSequence bigint,
            status text,
            parameterPayloadSha256 text,
            signalSnapshotId uuid,
            resultPayload bytea,
            resultPayloadSha256 text,
            failureCode int,
            failureMessage text,
            reasonsPayload bytea,
            schemaVersion int,
            terminalAtUtc timestamptz,
            updatedAtUtc timestamptz

            );

        CREATE TABLE IF NOT EXISTS trade.market_condition (
            workflowId uuid PRIMARY KEY,
            workflowEntityId text,
            inputWorkflowRevision bigint,
            commandId uuid,
            sourceEventId uuid,
            fundId int,
            instrumentRoot text,
            targetHorizon text,
            parameterSetId uuid,
            parameterSetVersion int,
            parameterPayloadSha256 text,
            snapshotId uuid,
            snapshotSha256 text,
            tradeability text,
            conditionType text,
            direction text,
            phase text,
            strength numeric,
            confidence numeric,
            primaryReasonCode text,
            resultPayload bytea,
            resultPayloadSha256 text,
            evaluatedAtUtc timestamptz,
            validUntilUtc timestamptz,
            marketDataAsOfUtc timestamptz,
            completedAtUtc timestamptz,
            updatedAtUtc timestamptz,
            volatilityBehavior text,
            liquidityQuality text,
            dataQuality text,
            upstreamAlignment text,
            evidencePayload bytea,
            conflictingEvidencePayload bytea,
            blockingReasonsPayload bytea,
            reasonsPayload bytea,
            summaryText text

            );

        CREATE TABLE IF NOT EXISTS trade.trade_selection_invocation_event (
            workflow_id uuid,
            invocation_id uuid,
            source_sequence bigint,
            event_id uuid,
            portfolio_id int,
            fund_id int,
            target_horizon smallint,
            lifecycle_status smallint,
            outcome smallint,
            occurred_at_utc timestamptz,
            reason_code text,
            selected_deployment_id uuid,
            selected_deployment_version int,
            selected_strategy_id uuid,
            selected_strategy_version int,
            selected_structure_id uuid,
            selected_structure_version int,
            selected_variant_id uuid,
            selected_variant_version int,
            candidate_set_sha256 text,
            binding_sha256 text,
            parameter_set_id uuid,
            parameter_version int,
            parameter_sha256 text,
            result_id uuid,
            result_sha256 text,
            result_payload bytea,
            event_payload bytea,
            PRIMARY KEY (workflow_id, invocation_id, source_sequence)

            );

        CREATE INDEX IF NOT EXISTS trade_selection_invocation_event_ordered ON trade.trade_selection_invocation_event (workflow_id, invocation_id, source_sequence DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_selection_history_by_fund_date (
            portfolio_id int,
            fund_id int,
            value_date date,
            occurred_at_utc timestamptz,
            workflow_id uuid,
            invocation_id uuid,
            event_id uuid,
            target_horizon smallint,
            outcome smallint,
            reason_code text,
            result_id uuid,
            result_sha256 text,
            PRIMARY KEY (portfolio_id, fund_id, value_date, occurred_at_utc, workflow_id, invocation_id)

            );

        CREATE INDEX IF NOT EXISTS trade_selection_history_by_fund_date_ordered ON trade.trade_selection_history_by_fund_date (portfolio_id, fund_id, value_date, occurred_at_utc DESC, workflow_id ASC, invocation_id ASC);

        CREATE TABLE IF NOT EXISTS trade.market_condition_assessment (
            workflow_id uuid PRIMARY KEY,
            payload bytea,
            payload_sha256 text

            );

        CREATE TABLE IF NOT EXISTS trade.market_condition_assessment_by_profile (
            market_profile_id text,
            instrument_root text,
            target_horizon text,
            evaluated_at_utc timestamptz,
            workflow_id uuid,
            payload bytea,
            payload_sha256 text,
            PRIMARY KEY (market_profile_id,instrument_root,target_horizon,evaluated_at_utc,workflow_id)

            );

        CREATE INDEX IF NOT EXISTS market_condition_assessment_by_profile_ordered ON trade.market_condition_assessment_by_profile (market_profile_id, instrument_root, target_horizon, evaluated_at_utc DESC, workflow_id ASC);

        CREATE TABLE IF NOT EXISTS trade.market_condition_by_fund (
            fundId int,
            instrumentRoot text,
            targetHorizon text,
            evaluatedAtUtc timestamptz,
            workflowId uuid,
            workflowEntityId text,
            inputWorkflowRevision bigint,
            commandId uuid,
            sourceEventId uuid,
            parameterSetId uuid,
            parameterSetVersion int,
            parameterPayloadSha256 text,
            snapshotId uuid,
            snapshotSha256 text,
            tradeability text,
            conditionType text,
            direction text,
            phase text,
            strength numeric,
            confidence numeric,
            primaryReasonCode text,
            resultPayload bytea,
            resultPayloadSha256 text,
            validUntilUtc timestamptz,
            marketDataAsOfUtc timestamptz,
            completedAtUtc timestamptz,
            updatedAtUtc timestamptz,
            volatilityBehavior text,
            liquidityQuality text,
            dataQuality text,
            upstreamAlignment text,
            evidencePayload bytea,
            conflictingEvidencePayload bytea,
            blockingReasonsPayload bytea,
            reasonsPayload bytea,
            summaryText text,
            PRIMARY KEY (fundId, instrumentRoot, targetHorizon, evaluatedAtUtc, workflowId)

            );

        CREATE INDEX IF NOT EXISTS market_condition_by_fund_ordered ON trade.market_condition_by_fund (fundId, instrumentRoot, targetHorizon, evaluatedAtUtc DESC, workflowId DESC);

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow (
            workflowId uuid PRIMARY KEY,
            workflowEntityId text,
            workflowDefinitionId text,
            workflowDefinitionVersion int,
            contractId text,
            timeFrameStartValueDate date,
            timePeriod text,
            triggerEventId uuid,
            correlationId uuid,
            status text,
            outcome text,
            currentStage text,
            workflowRevision bigint,
            lastEventId bigint,
            stateSchemaVersion int,
            statePayload bytea,
            stopReasonCode text,
            startedAtUtc timestamptz,
            terminalAtUtc timestamptz,
            updatedAtUtc timestamptz

            );

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow_active (
            workflowEntityId text PRIMARY KEY,
            workflowId uuid,
            contractId text,
            timeFrameStartValueDate date,
            timePeriod text,
            currentStage text,
            workflowRevision bigint,
            lastEventId bigint,
            stateSchemaVersion int,
            statePayload bytea,
            startedAtUtc timestamptz,
            updatedAtUtc timestamptz

            );

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow_start_attempt (
            workflowEntityId text,
            requestedAtUtc timestamptz,
            requestedWorkflowId uuid,
            decision text,
            activeWorkflowId uuid,
            startCommandId uuid,
            triggerEventId uuid,
            activeStage text,
            reasonCode text,
            sourceEventId bigint,
            PRIMARY KEY (workflowEntityId, requestedAtUtc, requestedWorkflowId)

            );

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_start_attempt_ordered ON trade.intrinsic_time_strategy_workflow_start_attempt (workflowEntityId, requestedAtUtc DESC, requestedWorkflowId DESC);

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow_timeline (
            workflowId uuid,
            eventId bigint,
            workflowEntityId text,
            workflowRevision bigint,
            stage text,
            eventName text,
            eventSchemaVersion int,
            eventPayload bytea,
            occurredAtUtc timestamptz,
            PRIMARY KEY (workflowId, eventId)

            );

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow_by_entity (
            workflowEntityId text,
            startedAtUtc timestamptz,
            workflowId uuid,
            status text,
            outcome text,
            currentStage text,
            workflowRevision bigint,
            terminalAtUtc timestamptz,
            stopReasonCode text,
            PRIMARY KEY (workflowEntityId, startedAtUtc, workflowId)

            );

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_by_entity_ordered ON trade.intrinsic_time_strategy_workflow_by_entity (workflowEntityId, startedAtUtc DESC, workflowId DESC);

        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_workflow_by_status_day (
            status text,
            startedDate date,
            startedAtUtc timestamptz,
            workflowId uuid,
            workflowEntityId text,
            outcome text,
            currentStage text,
            workflowRevision bigint,
            terminalAtUtc timestamptz,
            stopReasonCode text,
            PRIMARY KEY (status, startedDate, startedAtUtc, workflowId)

            );

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_by_status_day_ordered ON trade.intrinsic_time_strategy_workflow_by_status_day (status, startedDate, startedAtUtc DESC, workflowId DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_fill (
            orderId int,
            tradeId int,
            fillDate timestamptz,
            fillQuantity int,
            createdOn timestamptz,
            createdBy text,
            PRIMARY KEY (orderId, tradeId, fillDate)

            );

        CREATE INDEX IF NOT EXISTS trade_fill_ordered ON trade.trade_fill (orderId, tradeId desc, fillDate desc);

        CREATE TABLE IF NOT EXISTS trade.trade_fill_data (
            orderId int,
            tradeId int,
            contractId text,
            fillDate timestamptz,
            bidPrice numeric,
            askPrice numeric,
            commission numeric,
            optionLegAction text,
            createdOn timestamptz,
            createdBy text,
            PRIMARY KEY (orderId, tradeId, fillDate, contractId)

            );

        CREATE INDEX IF NOT EXISTS trade_fill_data_ordered ON trade.trade_fill_data (orderId, tradeId desc, fillDate desc, contractId asc);

        CREATE TABLE IF NOT EXISTS trade.trade_limit (
            tradeId int,
            tradeType text,
            riskMargin numeric,
            maxProfit numeric,
            maxLoss numeric,
            maxReturn numeric,
            maxLossLimit numeric,
            minProfitLimit numeric,
            maxProfitLimit numeric,
            minProfitTarget numeric,
            dailyProfitTarget numeric,
            createdOn timestamptz,
            createdBy text,
            updatedOn timestamptz,
            updatedBy text,
            PRIMARY KEY (tradeId, tradeType)

            );

        CREATE TABLE IF NOT EXISTS trade.trade_live_feed (
            orderId int,
            tradeId int,
            liveFeed boolean,
            PRIMARY KEY (orderId, tradeId)

            );

        CREATE INDEX IF NOT EXISTS trade_live_feed_ordered ON trade.trade_live_feed (orderId, tradeId DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_placement_signal (
            sequenceId bigint,
            contractId text,
            valueDate date,
            tradePlacementSignal text,
            tradePrice numeric,
            createdOn timestamptz,
            createdBy text,
            PRIMARY KEY (contractId, valueDate, sequenceId)

            );

        CREATE INDEX IF NOT EXISTS trade_placement_signal_ordered ON trade.trade_placement_signal (contractId, valueDate DESC, sequenceId DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_plan (
            orderId int,
            tradeId int,
            valueDate date,
            sequenceId bigint,
            actionDate timestamptz,
            tradeDate date,
            maturityDate date,
            tradeType text,
            actionType text,
            actionSubType text,
            actionState text,
            actionReason text,
            tradePnl numeric,
            forwardLossRatio double precision,
            lossProbability double precision,
            mScore double precision,
            maxProfit numeric,
            maxLoss numeric,
            minProfitTarget numeric,
            dailyProfitTarget numeric,
            assetPrice numeric,
            assetStdDev double precision,
            assetMean double precision,
            assetPriceChange double precision,
            marketTrend text,
            marketVolatility text,
            marketDirection text,
            vixVolatility text,
            tradeRisk text,
            fiftyDayMA double precision,
            fiveDayXMA double precision,
            putOTMProbability double precision,
            callOTMProbability double precision,
            shortPutGamma double precision,
            shortCallGamma double precision,
            gammaRisk text,
            netPrice numeric,
            forwardPrice numeric,
            forwardDelta double precision,
            stopLossLimit double precision,
            trendType text,
            trendStrength text,
            rsi double precision,
            rsiSlope double precision,
            tdi text,
            tdiStrength text,
            createdOn timestamptz,
            createdBy text,
            PRIMARY KEY (orderId, tradeId, valueDate, sequenceId)

            );

        CREATE INDEX IF NOT EXISTS trade_plan_ordered ON trade.trade_plan (orderId, tradeId DESC, valueDate DESC, sequenceId DESC);

        CREATE TABLE IF NOT EXISTS trade.trade_plan_forward_loss_limit (
            orderId int,
            tradeId int,
            valueDate date,
            tradeType text,
            limitType text,
            PRIMARY KEY (orderId, tradeId, valueDate, tradeType)

            );

        CREATE INDEX IF NOT EXISTS trade_plan_forward_loss_limit_ordered ON trade.trade_plan_forward_loss_limit (orderId, tradeId DESC, valueDate DESC, tradeType ASC);

        CREATE TABLE IF NOT EXISTS trade.trade_plan_forward_loss_ratio (
            partitionId int,
            valueDate date,
            forwardLossRatio double precision,
            sequenceId bigint,
            PRIMARY KEY (partitionId, valueDate, forwardLossRatio, sequenceId)

            );

        CREATE INDEX IF NOT EXISTS trade_plan_forward_loss_ratio_ordered ON trade.trade_plan_forward_loss_ratio (partitionId, valueDate desc, forwardLossRatio asc, sequenceId desc);

        CREATE TABLE IF NOT EXISTS trade.trade_position (
            orderId int,
            tradeId int,
            valueDate date,
            tradeType text,
            tradeStatus text,
            daysToExpiry int,
            commission numeric,
            deltaHedge int,
            netSpread numeric,
            tradeValue numeric,
            tradePnl numeric,
            assetPrice numeric,
            otmProbability double precision,
            forwardPrice numeric,
            forwardLossRatio double precision,
            lossProbability double precision,
            riskFreeRate double precision,
            createdOn timestamptz,
            createdBy text,
            updatedOn timestamptz,
            updatedBy text,
            PRIMARY KEY (orderId, tradeId, valueDate, tradeStatus, daysToExpiry, tradeType)

            );

        CREATE TABLE IF NOT EXISTS trade.trade_position_state (
            orderId int,
            tradeId int,
            tradePositionState text,
            openedOn timestamptz,
            openedBy text,
            PRIMARY KEY (orderId, tradeId)

            );

        CREATE INDEX IF NOT EXISTS trade_position_state_ordered ON trade.trade_position_state (orderId, tradeId desc);

        CREATE TABLE IF NOT EXISTS trade.trade_type_limit (
            tradeId int,
            tradeType text,
            maxLossLimit numeric,
            minProfitLimit numeric,
            maxProfitLimit numeric,
            PRIMARY KEY (tradeId, tradeType)

            );

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS volatilityBehavior text;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS liquidityQuality text;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS dataQuality text;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS upstreamAlignment text;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS evidencePayload bytea;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS conflictingEvidencePayload bytea;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS blockingReasonsPayload bytea;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS reasonsPayload bytea;

        ALTER TABLE trade.market_condition ADD COLUMN IF NOT EXISTS summaryText text;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS volatilityBehavior text;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS liquidityQuality text;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS dataQuality text;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS upstreamAlignment text;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS evidencePayload bytea;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS conflictingEvidencePayload bytea;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS blockingReasonsPayload bytea;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS reasonsPayload bytea;

        ALTER TABLE trade.market_condition_by_fund ADD COLUMN IF NOT EXISTS summaryText text;
        ALTER TABLE trade.strategy_position_history ADD COLUMN IF NOT EXISTS projection_sequence bigint NOT NULL DEFAULT 0;
        CREATE INDEX IF NOT EXISTS open_position_route_by_position ON trade.open_position_route(positionId);
        CREATE INDEX IF NOT EXISTS open_position_route_recovery_by_position ON trade.open_position_route_recovery(positionId);
        CREATE INDEX IF NOT EXISTS trade_selection_history_keyset ON trade.trade_selection_history_by_fund_date(portfolio_id,fund_id,value_date,occurred_at_utc DESC,workflow_id DESC,invocation_id DESC);
        """;

    /// <summary>Drops the trade schema and its database objects.</summary>
    internal const string Drop =
        """
        DROP SCHEMA IF EXISTS trade CASCADE;
        """;

    /// <summary>DropDuplicateIndexes persistence statement.</summary>
    internal const string DropDuplicateIndexes =
        """
        DROP INDEX IF EXISTS trade.order_execution_fill_ordered RESTRICT;
        DROP INDEX IF EXISTS trade.intrinsic_time_strategy_workflow_timeline_ordered RESTRICT;
        DROP INDEX IF EXISTS trade.trade_limit_ordered RESTRICT;
        DROP INDEX IF EXISTS trade.trade_type_limit_ordered RESTRICT;
        """;

    /// <summary>Drops the live feed recovery.</summary>
    internal const string DropLiveFeedRecovery =
        """
        DROP TABLE IF EXISTS trade.live_feed_recovery;
        """;

    /// <summary>EmulatorScenarioQuarantineCreate persistence statement.</summary>
    internal const string EmulatorScenarioQuarantineCreate =
        """
        CREATE SCHEMA IF NOT EXISTS trade;
        CREATE TABLE IF NOT EXISTS trade.emulator_scenario_quarantine (
            portfolioid int NOT NULL,
            fundid int NOT NULL,
            tradeid int NOT NULL,
            opening_order_id int NOT NULL,
            closing_order_id int NOT NULL,
            operation_id uuid NOT NULL,
            evidence_hash text NOT NULL,
            reason text NOT NULL,
            state text NOT NULL CHECK (state IN ('Pending','Complete')),
            created_at_utc timestamptz NOT NULL,
            receipt jsonb,
            PRIMARY KEY(portfolioid,fundid,tradeid)

            );CREATE OR REPLACE VIEW trade.established_trade_active AS SELECT t.* FROM trade.established_trade t
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=t.portfolioid AND q.fundid=t.fundid
                  AND q.tradeid=t.tradeid);
        CREATE OR REPLACE VIEW trade.established_trade_history_active AS SELECT t.* FROM trade.established_trade_history t
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=t.portfolioid AND q.fundid=t.fundid
                  AND q.tradeid=t.tradeid);
        CREATE OR REPLACE VIEW trade.strategy_position_current_active AS SELECT t.* FROM trade.strategy_position_current t
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=t.portfolioid AND q.fundid=t.fundid
                  AND q.tradeid=t.tradeid);
        CREATE OR REPLACE VIEW trade.trade_order_active AS SELECT t.* FROM trade.trade_order t
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=t.portfolioid AND q.fundid=t.fundid
                  AND (q.opening_order_id=t.orderid OR q.closing_order_id=t.orderid));
        CREATE OR REPLACE VIEW trade.order_execution_active AS SELECT t.* FROM trade.order_execution t
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=t.portfolioid AND q.fundid=t.fundid
                  AND (q.opening_order_id=t.orderid OR q.closing_order_id=t.orderid));
        CREATE OR REPLACE VIEW trade.strategy_position_history_active AS SELECT h.* FROM trade.strategy_position_history h
            WHERE NOT EXISTS (SELECT 1 FROM trade.strategy_position_current p JOIN trade.emulator_scenario_quarantine q
                ON q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid WHERE p.positionid=h.positionid);
        """;

    /// <summary>Append-only quarantine evidence; normal projections exclude both pending and completed corrections.</summary>
    internal const string EmulatorScenarioQuarantineRegistryCreate =
        """
        CREATE SCHEMA IF NOT EXISTS trade;
        CREATE TABLE IF NOT EXISTS trade.emulator_scenario_quarantine (
            portfolioid int NOT NULL,
            fundid int NOT NULL,
            tradeid int NOT NULL,
            opening_order_id int NOT NULL,
            closing_order_id int NOT NULL,
            operation_id uuid NOT NULL,
            evidence_hash text NOT NULL,
            reason text NOT NULL,
            state text NOT NULL CHECK (state IN ('Pending','Complete')),
            created_at_utc timestamptz NOT NULL,
            receipt jsonb,
            PRIMARY KEY(portfolioid,fundid,tradeid)

            );
        """;

    /// <summary>Defines the live feed recovery create schema operation.</summary>
    internal const string LiveFeedRecoveryCreate =
        """
        CREATE SCHEMA IF NOT EXISTS trade;
        CREATE TABLE IF NOT EXISTS trade.live_feed_recovery (
            value_date date NOT NULL,
            trade_id text NOT NULL,
            contract_id text NOT NULL,
            updated_at timestamptz NOT NULL,
            PRIMARY KEY (value_date, trade_id, contract_id)

            );
        """;

    /// <summary>PersistenceTradeSchemaDbStatement15 database operation.</summary>
    internal const string PersistenceTradeSchemaDbStatement15 =
        """
        SELECT 1;
        """;

    /// <summary>PersistenceTradeSchemaDbStatement16 database operation.</summary>
    internal const string PersistenceTradeSchemaDbStatement16 =
        """
        SELECT 1;
        """;

    /// <summary>PersistenceTradeSchemaDbStatement17 database operation.</summary>
    internal const string PersistenceTradeSchemaDbStatement17 =
        """
        DROP TABLE IF EXISTS trade.position_eod_recovery;
        """;

    /// <summary>PositionEndOfDayRecoveryCreate persistence statement.</summary>
    internal const string PositionEndOfDayRecoveryCreate =
        """
        CREATE TABLE IF NOT EXISTS trade.position_eod_recovery (
            position_id uuid NOT NULL,
            value_date date NOT NULL,
            position_identity bytea NOT NULL,
            boundary_utc timestamptz NOT NULL,
            state text NOT NULL DEFAULT 'Pending',
            attempts integer NOT NULL DEFAULT 0,
            next_attempt_at timestamptz NOT NULL,
            lease_id uuid,
            lease_until timestamptz,
            last_error text NOT NULL DEFAULT '',
            updated_at timestamptz NOT NULL,
            PRIMARY KEY(position_id,value_date),
            CHECK(state IN ('Pending','Working','Complete'))

            );
        CREATE INDEX IF NOT EXISTS position_eod_recovery_due ON trade.position_eod_recovery(next_attempt_at,position_id,value_date)
            WHERE state<>'Complete';
        """;

    /// <summary>Defines the strategy execution handoff create schema operation.</summary>
    internal const string StrategyExecutionHandoffCreate =
        """
        CREATE TABLE IF NOT EXISTS trade.strategy_execution_handoff (
            handoff_id text PRIMARY KEY,
            workflow_id uuid NOT NULL,
            revision bigint NOT NULL,
            phase integer NOT NULL,
            updated_at timestamptz NOT NULL,
            payload bytea NOT NULL

            );
        CREATE INDEX IF NOT EXISTS strategy_execution_handoff_workflow ON trade.strategy_execution_handoff(workflow_id);
        CREATE INDEX IF NOT EXISTS strategy_execution_handoff_pending ON trade.strategy_execution_handoff(handoff_id) WHERE phase<6;
        """;

    /// <summary>StrategySignalQueueCreate persistence statement.</summary>
    internal const string StrategySignalQueueCreate =
        """
        CREATE TABLE IF NOT EXISTS trade.intrinsic_time_strategy_signal_queue (
            workflowEntityId text PRIMARY KEY

            );

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_trigger
            ON trade.intrinsic_time_strategy_workflow (workflowEntityId, triggerEventId);
        """;

    /// <summary>StrategySignalQueueDrop persistence statement.</summary>
    internal const string StrategySignalQueueDrop =
        """
        DROP INDEX IF EXISTS trade.intrinsic_time_strategy_workflow_trigger;
        DROP TABLE IF EXISTS trade.intrinsic_time_strategy_signal_queue;
        """;

    /// <summary>StrategyUpdatesQueueCreate persistence statement.</summary>
    internal const string StrategyUpdatesQueueCreate =
        """
        ALTER TABLE trade.intrinsic_time_strategy_workflow
            ADD COLUMN IF NOT EXISTS signalatutc timestamptz,
            ADD COLUMN IF NOT EXISTS signalsequence bigint NOT NULL DEFAULT 0,
            ADD COLUMN IF NOT EXISTS assignmentkey text;

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_queue_order
            ON trade.intrinsic_time_strategy_workflow
            (contractid, timeperiod, assignmentkey, signalatutc DESC, signalsequence DESC, workflowid DESC)
            WHERE assignmentkey IS NOT NULL;

        CREATE INDEX IF NOT EXISTS intrinsic_time_strategy_workflow_legacy_order
            ON trade.intrinsic_time_strategy_workflow
            (contractid, timeperiod, COALESCE(signalatutc, startedatutc) DESC, signalsequence DESC, workflowid DESC)
            WHERE assignmentkey IS NULL;
        """;

    /// <summary>StrategyUpdatesQueueDrop persistence statement.</summary>
    internal const string StrategyUpdatesQueueDrop =
        """
        DROP INDEX IF EXISTS trade.intrinsic_time_strategy_workflow_queue_order;
        DROP INDEX IF EXISTS trade.intrinsic_time_strategy_workflow_legacy_order;
        ALTER TABLE IF EXISTS trade.intrinsic_time_strategy_workflow
            DROP COLUMN IF EXISTS assignmentkey,
            DROP COLUMN IF EXISTS signalsequence,
            DROP COLUMN IF EXISTS signalatutc;
        """;

}
