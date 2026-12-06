namespace TomasAI.IFM.Application.Storage.TradePlanDb.Schema;

/// <summary>Contains PostgreSQL schema statements for TradePlanDb.</summary>
public static class TradePlanSchemaSql
{
    /// <summary>Creates the trade plan schema and its database objects.</summary>
    internal const string Create =
        """
        CREATE SCHEMA IF NOT EXISTS trade_plan;
        CREATE TABLE IF NOT EXISTS trade_plan.iron_condor_trade_plan (
            portfolioId integer,
            fundId integer,
            orderId integer,
            tradeId integer,
            positionId uuid,
            valueDate date,
            planRevision bigint,
            calculatedAtUtc timestamptz,
            state text,
            requiresExit boolean,
            contentHash text,
            payload bytea,
            PRIMARY KEY (portfolioId,fundId,orderId,tradeId,positionId,valueDate,planRevision)

            );
        CREATE TABLE IF NOT EXISTS trade_plan.vertical_spread_trade_plan (
            portfolioId integer,
            fundId integer,
            orderId integer,
            tradeId integer,
            positionId uuid,
            valueDate date,
            planRevision bigint,
            calculatedAtUtc timestamptz,
            state text,
            requiresExit boolean,
            contentHash text,
            payload bytea,
            PRIMARY KEY (portfolioId,fundId,orderId,tradeId,positionId,valueDate,planRevision)

            );
        CREATE TABLE IF NOT EXISTS trade_plan.futures_trade_plan (
            portfolioId integer,
            fundId integer,
            orderId integer,
            tradeId integer,
            positionId uuid,
            valueDate date,
            planRevision bigint,
            calculatedAtUtc timestamptz,
            state text,
            requiresExit boolean,
            contentHash text,
            payload bytea,
            PRIMARY KEY (portfolioId,fundId,orderId,tradeId,positionId,valueDate,planRevision)

            );
        CREATE TABLE IF NOT EXISTS trade_plan.position_trade_plan_activity_by_date (
            valueDate date,
            calculatedAtUtc timestamptz,
            portfolioId integer,
            fundId integer,
            orderId integer,
            tradeId integer,
            positionId uuid,
            strategyKind smallint,
            planRevision bigint,
            state smallint,
            requiresExit boolean,
            contentHash text,
            payload bytea,
            PRIMARY KEY (valueDate,calculatedAtUtc,portfolioId,fundId,orderId,tradeId,positionId,planRevision)

            );
        CREATE TABLE IF NOT EXISTS trade_plan.position_exit_workflow (
            portfolioId integer,
            fundId integer,
            orderId integer,
            tradeId integer,
            positionId uuid,
            valueDate date,
            updatedAtUtc timestamptz,
            exitDecisionId uuid,
            stageRevision bigint,
            strategyKind smallint,
            state smallint,
            sourcePlanEventId uuid,
            payload bytea,
            PRIMARY KEY (portfolioId,fundId,orderId,tradeId,positionId,valueDate,updatedAtUtc,exitDecisionId,stageRevision)

            );
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS sequenceId bigint;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionDate timestamptz;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tradeDate date;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS maturityDate date;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tradeType text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionType text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionSubType text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionState text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionReason text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tradePnl numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardLossRatio double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS lossProbability double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS mScore double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS maxProfit numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS maxLoss numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS minProfitTarget numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS dailyProfitTarget numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS assetPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS assetStdDev double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS assetMean double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS assetPriceChange double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS marketTrend text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS marketVolatility text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS marketDirection text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS vixVolatility text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS volatilityPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tradeRisk text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS fiftyDayMA double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS fiveDayXMA double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS putOTMProbability double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS callOTMProbability double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS shortPutGamma double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS shortCallGamma double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS gammaRisk text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS netPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardDelta double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS stopLossLimit double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS trendType text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS trendStrength text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS rsi double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS rsiSlope double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tdi text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS tdiStrength text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS createdOn timestamptz;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS createdBy text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS sourceEventId uuid;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS positionSequence bigint;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS routeGeneration bigint;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS calculationVersion text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS inputStatus text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS snapshotPayload bytea;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS actionDateTime timestamptz;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS dailyPnl numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS dailyLoss numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS dailyLossLimit numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS lossHeadroom numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardDailyPnl numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardLoss numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardLossHeadroom numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS projectedPositionValueChange numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS estimatedExitCommission numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS estimatedExitSlippage numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS estimatedExitCosts numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS putSpreadPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS callSpreadPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS combinedSpreadPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS putForwardPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS callForwardPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS combinedForwardPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS currentPositionValue numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS forwardPositionValue numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS estimatedCloseValue numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS netDelta double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS netGamma double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS netVega double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS netTheta double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS underlyingPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS distanceToShortPut numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS distanceToShortCall numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS timeToExpiryDays double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS scenarioHorizonSeconds bigint;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS scenarioUnderlyingPrice numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS scenarioUnderlyingMove numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS scenarioVolatilityShift double precision;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS scenarioKind text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS pricingModelVersion text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS oldestQuoteAtUtc timestamptz;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS riskValidUntilUtc timestamptz;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS calculationStatus text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS exitRecommended boolean;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS exitReason text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS quantity integer;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS contractMultiplier numeric;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS currency text;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS riskParameterSetId uuid;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS riskParameterSetVersion integer;
        ALTER TABLE trade_plan.iron_condor_trade_plan ADD COLUMN IF NOT EXISTS riskParameterSetHash text;
        -- The daily latest observation and intraday chart use time, not revision order.
        CREATE INDEX IF NOT EXISTS iron_condor_trade_plan_observation_time
            ON trade_plan.iron_condor_trade_plan
            (portfolioId,fundId,orderId,tradeId,positionId,valueDate,calculatedAtUtc DESC,planRevision DESC)
            INCLUDE (combinedSpreadPrice,combinedForwardPrice,calculationVersion);
        CREATE INDEX IF NOT EXISTS position_trade_plan_activity_recent ON trade_plan.position_trade_plan_activity_by_date (valueDate,calculatedAtUtc DESC,portfolioId DESC,fundId DESC,orderId DESC,tradeId DESC,positionId DESC,planRevision DESC);
        """;

    /// <summary>Explicit schema removal for administrative teardown.</summary>
    internal const string Drop =
        """
        DROP SCHEMA IF EXISTS trade_plan CASCADE;
        """;

    /// <summary>IronCondorExitIntentCreate persistence statement.</summary>
    internal const string IronCondorExitIntentCreate =
        """
        CREATE TABLE IF NOT EXISTS trade_plan.iron_condor_exit_intent (
            positionid uuid PRIMARY KEY,
            payload bytea NOT NULL,
            state text NOT NULL DEFAULT 'Pending' CHECK(state IN ('Pending','Working','Dispatched')),
            attempts integer NOT NULL DEFAULT 0,
            nextattempt timestamptz NOT NULL DEFAULT now(),
            leaseid uuid,
            leaseuntil timestamptz,
            lasterror text NOT NULL DEFAULT ''

            );
        ALTER TABLE trade_plan.iron_condor_exit_intent ADD COLUMN IF NOT EXISTS lastprogress text NOT NULL DEFAULT '';
        ALTER TABLE trade_plan.iron_condor_exit_intent ADD COLUMN IF NOT EXISTS finalized boolean NOT NULL DEFAULT false;
        ALTER TABLE trade_plan.iron_condor_exit_intent ADD COLUMN IF NOT EXISTS pendingprogress bytea;
        ALTER TABLE trade_plan.iron_condor_exit_intent ADD COLUMN IF NOT EXISTS pendingstamp text;
        CREATE INDEX IF NOT EXISTS iron_condor_exit_intent_due ON trade_plan.iron_condor_exit_intent(nextattempt)
            WHERE state<>'Dispatched';
        """;

    /// <summary>PersistenceTradePlanSchemaDbStatement1 database operation.</summary>
    internal const string PersistenceTradePlanSchemaDbStatement1 =
        """
        SELECT 1;
        """;

    /// <summary>PersistenceTradePlanSchemaDbStatement2 database operation.</summary>
    internal const string PersistenceTradePlanSchemaDbStatement2 =
        """
        DROP TABLE IF EXISTS trade_plan.iron_condor_exit_intent;
        """;

    /// <summary>QuarantineViews persistence statement.</summary>
    internal const string QuarantineViews =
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

            );CREATE OR REPLACE VIEW trade_plan.futures_trade_plan_active AS SELECT p.* FROM trade_plan.futures_trade_plan p
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid);
        CREATE OR REPLACE VIEW trade_plan.iron_condor_trade_plan_active AS SELECT p.* FROM trade_plan.iron_condor_trade_plan p
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid);
        CREATE OR REPLACE VIEW trade_plan.vertical_spread_trade_plan_active AS SELECT p.* FROM trade_plan.vertical_spread_trade_plan p
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid);
        CREATE OR REPLACE VIEW trade_plan.position_trade_plan_activity_by_date_active AS SELECT p.* FROM trade_plan.position_trade_plan_activity_by_date p
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid);
        CREATE OR REPLACE VIEW trade_plan.position_exit_workflow_active AS SELECT p.* FROM trade_plan.position_exit_workflow p
            WHERE NOT EXISTS (SELECT 1 FROM trade.emulator_scenario_quarantine q
                WHERE q.portfolioid=p.portfolioid AND q.fundid=p.fundid AND q.tradeid=p.tradeid);
        """;

}
