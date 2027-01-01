# High-Level Design & Implementation Specification
## Institutional Investor Reporting & Transaction Cost Analysis (TCA) Engine

**System Context:** RTH-Only Multi-Asset Intrinsic Time Strategy (`ES`, `ZN`, `CL`, `GC`)  
**Tech Stack Alignment:** Rust Core Engine (`databento` + Rithmic `R | Protocol API`), NATS Messaging, PostgreSQL / ScyllaDB Storage, Management Server / Reporting Worker  
**Intended Use:** Architecture & implementation blueprint for code generation (e.g., Codex) once the core trading engine is operational.  
**Design Goal:** Zero hot-path latency overhead while capturing nanosecond-accurate TCA, regime attribution, and investor-grade tear sheets from Day One.

---

## 1. System Architecture & Data Flow

To protect the trading engine's determinism and avoid blocking I/O during Regular Trading Hours (RTH) order slicing, the reporting pipeline uses an **asynchronous, append-only event architecture**:

```text
┌─────────────────────────────────────────────────────────────────────────┐
│                        RUST TRADING ENGINE (HOT PATH)                   │
│                                                                         │
│  [Databento Mbp1] ──► [Intrinsic Time & EMA State] ──► [Mbp1 Slicer]    │
│                              │                               │          │
│                       (Signal Trigger)               (Rithmic Fills)    │
│                              ▼                               ▼          │
│               ┌──────────────────────────────────────────────┐          │
│               │   Non-Blocking Telemetry Channel (crossbeam) │          │
│               └──────────────────────┬───────────────────────┘          │
└──────────────────────────────────────┼──────────────────────────────────┘
                                       │ (Zero-allocation / async flush)
                                       ▼
┌─────────────────────────────────────────────────────────────────────────┐
│                     MANAGEMENT & REPORTING SERVER                       │
│                                                                         │
│  1. Async Ingestion Worker (NATS / Tokio) ──► PostgreSQL (TCA & NAV)    │
│  2. EOD Reconciliation Cron (4:15 PM ET)  ──► StoneX / Rithmic PnL Sync │
│  3. Report Generator Service (SQL + Polars/Python) ──► Tear Sheets/PDFs │
└─────────────────────────────────────────────────────────────────────────┘
```

### Core Design Principles
1. **Fire-and-Forget Hot Path:** The trading thread pushes lightweight `TelemetryEvent` structs into a bounded `crossbeam` channel. A background Tokio task serializes and publishes them to NATS or writes them directly to PostgreSQL.
2. **Immutable Event Sourcing:** Never overwrite order or fill states in place. Store immutable parent signals, child slices, and daily NAV snapshots so any historical report can be recomputed deterministically.
3. **Single Source of Truth:** All investor tear sheets, TCA curves, and compliance logs are generated from SQL views over two primary fact tables plus a daily NAV ledger.

---

## 2. Shared Rust Telemetry Contract (Hot-Path Interface)

When integrating into the existing Rust trading workspace, expose a minimal event enum from a shared domain crate so the trading engine has zero direct dependency on PostgreSQL or reporting libraries.

```rust
use serde::{Deserialize, Serialize};
use uuid::Uuid;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub enum EmaRegime {
    Bullish,    // 5m EMA(20) > EMA(50) > EMA(200)
    Bearish,    // 5m EMA(20) < EMA(50) < EMA(200)
    Rangebound, // Intertwined / non-aligned EMAs
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub enum SignalIntent {
    Entry,
    Exit,
    FlattenEod,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub enum TelemetryEvent {
    SignalTriggered {
        signal_id: Uuid,
        trading_date: String,       // YYYY-MM-DD (America/New_York)
        symbol: String,             // e.g., "ESH7"
        root_symbol: String,        // "ES", "ZN", "CL", "GC"
        side: i16,                  // 1 = Buy, -1 = Sell
        intent: SignalIntent,
        target_qty: i32,
        trigger_ts_ns: u64,         // Databento ts_event
        arrival_bid: f64,
        arrival_ask: f64,
        arrival_bbo_size: u32,
        atr_14_5m: f64,
        ema_regime: EmaRegime,
    },
    SliceSent {
        slice_id: Uuid,
        signal_id: Uuid,
        rithmic_order_id: String,
        slice_seq: i32,
        sent_ts_ns: u64,
        order_qty: i32,
        limit_price: f64,
        bbo_bid_at_send: f64,
        bbo_ask_at_send: f64,
    },
    SliceFillUpdate {
        slice_id: Uuid,
        signal_id: Uuid,
        ack_ts_ns: Option<u64>,
        fill_ts_ns: u64,
        filled_qty: i32,
        avg_fill_price: f64,
        commission_fee: f64,
    },
    ParentCompleted {
        signal_id: Uuid,
        last_fill_ts_ns: u64,
        filled_qty: i32,
        fill_vwap: Option<f64>,
        total_commission: f64,
        realized_pnl_gross: Option<f64>,
        status: String,             // "COMPLETED", "PARTIAL", "CANCELLED"
    },
    EodFlatConfirmed {
        trading_date: String,
        root_symbol: String,
        flat_ts_ns: u64,
        net_position: i32,          // Must be 0
    },
}
```

---

## 3. Database Schema Design (PostgreSQL)

Implement these three core tables in the management server database. **Populating these tables from the first live `ES` trade ensures historical Arrival Price data is never lost.**

### Table 1: `parent_signals` (One row per intrinsic time entry or exit)
Captures the exact market state at the nanosecond the directional-change threshold triggered.

```sql
CREATE TABLE parent_signals (
    signal_id           UUID PRIMARY KEY,
    trading_date        DATE NOT NULL,
    symbol              VARCHAR(16) NOT NULL,       -- e.g., 'ESH7', 'ZNH7', 'CLG7', 'GCG7'
    root_symbol         VARCHAR(8) NOT NULL,        -- 'ES', 'ZN', 'CL', 'GC'
    side                SMALLINT NOT NULL,          -- 1 = Buy, -1 = Sell
    intent              VARCHAR(16) NOT NULL,       -- 'ENTRY', 'EXIT', 'FLATTEN_EOD'
    target_qty          INTEGER NOT NULL,
    
    -- Timestamps (Nanoseconds UTC from Databento / System)
    trigger_ts_ns       BIGINT NOT NULL,            -- Databento ts_event that triggered signal
    first_slice_ts_ns   BIGINT,                     -- Timestamp first child order sent to Rithmic
    last_fill_ts_ns     BIGINT,                     -- Timestamp final fill received
    
    -- Market Context & Regime at Trigger
    arrival_bid         DOUBLE PRECISION NOT NULL,
    arrival_ask         DOUBLE PRECISION NOT NULL,
    arrival_mid         DOUBLE PRECISION NOT NULL,
    arrival_bbo_size    INTEGER NOT NULL,           -- Top-of-book depth on taking side
    atr_14_5m           DOUBLE PRECISION NOT NULL,  -- 5-min ATR(14) value at entry
    ema_regime          VARCHAR(16) NOT NULL,       -- 'BULLISH', 'BEARISH', 'RANGEBOUND'
    
    -- Aggregated Execution Summary (Updated upon parent completion)
    filled_qty          INTEGER DEFAULT 0,
    fill_vwap           DOUBLE PRECISION,
    total_commission    NUMERIC(12, 4) DEFAULT 0,
    realized_pnl_gross  NUMERIC(14, 2),
    status              VARCHAR(16) NOT NULL        -- 'OPEN', 'COMPLETED', 'PARTIAL', 'CANCELLED'
);

CREATE INDEX idx_parent_signals_date_root ON parent_signals (trading_date, root_symbol);
```

### Table 2: `child_slices` (One row per Rithmic `IOC` / Limit order)
Captures granular slicer performance for capacity and clip-size analysis.

```sql
CREATE TABLE child_slices (
    slice_id            UUID PRIMARY KEY,
    signal_id           UUID NOT NULL REFERENCES parent_signals(signal_id),
    rithmic_order_id    VARCHAR(64) NOT NULL,
    slice_seq           INTEGER NOT NULL,           -- 1, 2, 3... within parent signal
    sent_ts_ns          BIGINT NOT NULL,
    ack_ts_ns           BIGINT,
    fill_ts_ns          BIGINT,
    order_qty           INTEGER NOT NULL,
    limit_price         DOUBLE PRECISION NOT NULL,
    filled_qty          INTEGER NOT NULL DEFAULT 0,
    avg_fill_price      DOUBLE PRECISION,
    bbo_bid_at_send     DOUBLE PRECISION NOT NULL,
    bbo_ask_at_send     DOUBLE PRECISION NOT NULL,
    commission_fee      NUMERIC(10, 4) NOT NULL DEFAULT 0
);

CREATE INDEX idx_child_slices_signal ON child_slices (signal_id);
```

### Table 3: `daily_sleeve_nav` (End-of-Day Reconciliation & Compliance Ledger)
Populated automatically at **4:15 PM ET** each trading day after all RTH flatten windows complete.

```sql
CREATE TABLE daily_sleeve_nav (
    trading_date        DATE NOT NULL,
    root_symbol         VARCHAR(8) NOT NULL,        -- 'ES', 'ZN', 'CL', 'GC', or 'PORTFOLIO'
    starting_equity     NUMERIC(16, 2) NOT NULL,
    gross_pnl           NUMERIC(14, 2) NOT NULL,
    commissions_fees    NUMERIC(12, 2) NOT NULL,
    slippage_cost       NUMERIC(12, 2) NOT NULL,
    net_pnl             NUMERIC(14, 2) NOT NULL,
    ending_equity       NUMERIC(16, 2) NOT NULL,
    daily_return_pct    DOUBLE PRECISION NOT NULL,
    
    -- Risk & Operational Compliance Metrics
    peak_margin_used    NUMERIC(14, 2) NOT NULL,
    peak_contracts_held INTEGER NOT NULL,
    trade_count         INTEGER NOT NULL,
    eod_flat_verified   BOOLEAN NOT NULL,           -- True iff net_position == 0 at cutoff
    eod_flat_ts_ns      BIGINT,                     -- Exact timestamp position hit 0
    
    PRIMARY KEY (trading_date, root_symbol)
);
```

---

## 4. Instrument Reference Metadata (Contract Specs & Flatten Cutoffs)

Store static contract parameters in a configuration table or Rust enum so TCA tick conversions and compliance cutoffs are computed consistently across all four futures markets:

| Root Symbol | Contract Name | Exchange | Tick Size | Tick Value ($) | Point Value ($) | RTH Flatten Window (ET) | Hard Flat Cutoff (ET) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **`ES`** | E-mini S&P 500 | CME | `0.25` | `$12.50` | `$50.00` | `15:55 - 16:00` | `16:00:00` |
| **`ZN`** | 10-Year T-Note | CBOT | `0.015625` (`0.5/32`) | `$15.625` | `$1,000.00` | `14:55 - 15:00` | `15:00:00` |
| **`CL`** | WTI Crude Oil | NYMEX | `0.01` | `$10.00` | `$1,000.00` | `14:20 - 14:30` | `14:30:00` |
| **`GC`** | Gold Futures | COMEX | `0.10` | `$10.00` | `$100.00` | `13:20 - 13:30` | `13:30:00` |

---

## 5. Mathematical Definitions & Report Modules

The management server's reporting engine computes five standardized institutional report modules from the schema above.

### Module 1: Monthly Investor Tear Sheet (Performance & Risk)
* **Daily Net Return ($R_t$):**
  $$R_t = rac{	ext{Net PnL}_t}{	ext{Starting Equity}_t}$$
* **Annualized Sharpe Ratio (252 trading days):**
  $$	ext{Sharpe} = rac{ar{R} - R_f}{\sigma_R} 	imes \sqrt{252}$$
* **Annualized Sortino Ratio (Downside Deviation $\sigma_D$):**
  $$	ext{Sortino} = rac{ar{R} - R_f}{\sigma_D} 	imes \sqrt{252}, \quad \sigma_D = \sqrt{rac{1}{N}\sum_{R_t < 0} R_t^2}$$
* **Maximum Drawdown (MDD) & Calmar Ratio:**
  $$	ext{MDD}_t = rac{	ext{Peak Equity}_t - 	ext{Equity}_t}{	ext{Peak Equity}_t}, \quad 	ext{Calmar} = rac{	ext{Annualized Return}}{\max(	ext{MDD})}$$
* **Monthly Performance Matrix:** Standard 12-month grid (Jan–Dec) plus YTD and ITD compounded returns (displayed both Gross and Net of fees).

### Module 2: Transaction Cost Analysis (TCA) & Capacity Curves
* **Implementation Shortfall (Signed Slippage in Ticks):**
  $$	ext{Slippage}_{	ext{ticks}} = rac{	ext{side} 	imes (	ext{Fill VWAP} - 	ext{Arrival Touch})}{	ext{Tick Size}}$$
  *(Where `Arrival Touch = arrival_ask` for Buys and `arrival_bid` for Sells. A value of `0.0` means zero slippage beyond the spread; negative values indicate price improvement).*
* **Total Slippage Dollar Cost per Parent Signal:**
  $$	ext{Slippage}_{\$} = 	ext{Slippage}_{	ext{ticks}} 	imes 	ext{Tick Value} 	imes 	ext{Filled Qty}$$
* **Capacity Bucket Aggregation:**
  Group `parent_signals` by `root_symbol` and `target_qty` buckets (`1–5`, `6–25`, `26–100`, `101–250`, `250+` contracts) and compute:
  * Mean and 95th-percentile $	ext{Slippage}_{	ext{ticks}}$
  * Fill completion rate ($\sum 	ext{filled\_qty} / \sum 	ext{target\_qty}$)
  * Average execution duration (`last_fill_ts_ns - trigger_ts_ns` in milliseconds)

### Module 3: 5-Minute EMA Regime & Session Attribution
* **Regime Grouping:** Group completed round-trip trades by entry `ema_regime` (`BULLISH`, `BEARISH`, `RANGEBOUND`) and calculate:
  * Trade Count & % of Total Volume
  * Win Rate (`Winning Trades / Total Trades`)
  * Profit Factor ($\sum 	ext{Gross Wins} / |\sum 	ext{Gross Losses}|$)
  * Net PnL Contribution ($)
* **RTH Intraday Bucket Breakdown:** Convert `trigger_ts_ns` to `America/New_York`, group into 30-minute intervals (`09:30–10:00`, `10:00–10:30`, ..., `15:30–16:00`), and report PnL and average slippage per bucket to verify clean execution during staggered unwind windows.

### Module 4: Cross-Asset Diversification & "Crisis Alpha"
* **Sleeve PnL & Risk Contribution:** Side-by-side performance breakdown for `ES`, `ZN`, `CL`, and `GC` showing each ticker's % of total net PnL vs. % of total portfolio risk.
* **Pairwise Correlation Matrix:** Compute Pearson correlation on `daily_return_pct` across `ES`, `ZN`, `CL`, and `GC` over rolling 30-day, 90-day, and Inception-to-Date (ITD) windows.
* **Worst Equity Days Stress Table:** Filter the worst 5% of `ES` market days (or S&P 500 cash down days > 1.0%) and display side-by-side daily PnL for `ES`, `ZN`, `CL`, `GC`, and `PORTFOLIO`.

### Module 5: Operational Due Diligence (ODD) Audit Log
* **Daily Flat Compliance Rate:** Percentage of trading days where `eod_flat_verified = TRUE` prior to each instrument's hard cutoff.
* **Margin-to-Equity Utilization:** Daily distribution of `peak_margin_used / starting_equity`.
* **Backtest-to-Live Tracking Error:** Automated comparison of live `daily_sleeve_nav.net_pnl` against a nightly shadow backtest run on the exact same Databento historical file.

---

## 6. Phased Implementation Plan (For Codex / Post-Core Build)

When core trading engine development is complete, implement this reporting subsystem in three incremental sprints:

### Sprint 1: Hot-Path Telemetry Emitter & Ingestion Worker (1–2 Days)
* **Tasks:**
  1. Add `TelemetryEvent` struct to the shared Rust domain crate.
  2. Wire a non-blocking `crossbeam_channel::bounded(16_384)` into the `ParentOrderSlicer` and Rithmic `OrderPlant` handler.
  3. Build an async Tokio ingestion worker on the management server (consuming via NATS or channel) that executes idempotent `INSERT ... ON CONFLICT` batch writes into `parent_signals` and `child_slices`.
* **Acceptance Criteria:** Live or paper trades in `ES` populate `parent_signals` and `child_slices` with nanosecond timestamps and zero impact on hot-path order latency.

### Sprint 2: EOD Reconciliation & Compliance Cron (2–3 Days)
* **Tasks:**
  1. Schedule a daily job at **16:15 ET** (Monday–Friday) on the management server.
  2. Query Rithmic's PnL Plant / StoneX daily statement summary to reconcile exact commissions, exchange/NFA fees, realized PnL, peak margin used, and `net_position == 0`.
  3. Insert verified per-ticker and `PORTFOLIO` rows into `daily_sleeve_nav`.
  4. Emit an automated end-of-day operational summary (alerting immediately if `eod_flat_verified` is ever `FALSE`).
* **Acceptance Criteria:** `daily_sleeve_nav` balances to the penny against StoneX daily statements.

### Sprint 3: Automated Investor Tear Sheet & TCA Report Generator (3–4 Days)
* **Tasks:**
  1. Implement SQL aggregation queries / views for Modules 1–5.
  2. Build a report generation service (Rust or Python `polars` + `weasyprint`) that renders two clean outputs on demand or on month-end:
     * **Internal Quant/TCA Report:** Clip-size slippage curves, `IOC` fill completion rates, 5-min EMA regime profit factors, and backtest-vs-live drift.
     * **External Investor Tear Sheet (PDF/HTML):** Monthly return matrix, Sharpe/Sortino/Calmar ratios, drawdown curve, cross-asset correlation matrix, and margin utilization summary.
* **Acceptance Criteria:** One-command or scheduled generation of investor-ready PDF tear sheets and internal TCA diagnostics.

---

## 7. Recommended Repository & Module Layout

```text
management-server/
├── migrations/
│   └── 001_init_tca_and_nav.sql      # PostgreSQL tables & indexes (Section 3)
├── src/
│   ├── telemetry_model.rs            # Shared TelemetryEvent & EmaRegime structs (Section 2)
│   ├── ingestor.rs                   # NATS / channel listener -> Postgres batch writer
│   ├── eod_reconciler.rs             # 4:15 PM ET Rithmic/StoneX PnL & flat verifier
│   ├── analytics/
│   │   ├── tca.rs                    # Implementation shortfall & clip-size bucket queries
│   │   ├── performance.rs            # Sharpe, Sortino, MDD, rolling correlation math
│   │   └── attribution.rs            # 5-min EMA regime & intraday time-bucket breakdowns
│   └── exporter/
│       └── tear_sheet.rs             # Renders monthly HTML/PDF investor report
└── templates/
    └── investor_tearsheet.html       # Clean, institutional CSS template for PDF export
```
