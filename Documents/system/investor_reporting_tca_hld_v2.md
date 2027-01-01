# High-Level Design & Implementation Specification (v2)
## Institutional Investor Reporting & Transaction Cost Analysis (TCA) Engine

**System Context:** RTH-Only Multi-Asset Intrinsic Time Strategy (`ES`, `ZN`, `CL`, `GC`)  
**Tech Stack Alignment:**  
* **Trading Engine (Hot Path):** Rust (`databento` + Rithmic `R | Protocol API` + `async-nats` + `rmp-serde` / MessagePack)  
* **Messaging Backbone:** NATS / JetStream (`telemetry.tca.*` subjects)  
* **Management & Reporting Server:** C# / .NET (`NATS.Net`, `MessagePack-CSharp`, `Npgsql` / EF Core / Dapper, QuestPDF / Razor HTML-to-PDF)  
* **Persistence:** PostgreSQL  

**Intended Use:** Architecture & implementation blueprint for code generation (e.g., Codex) once the core Rust trading engine is operational.  
**Design Goal:** Zero hot-path latency overhead in Rust while capturing nanosecond-accurate TCA, regime attribution, and investor-grade tear sheets inside the C# Management Server from Day One.

---

## 1. Cross-Language Architecture & NATS Data Flow

To protect the Rust trading engine's determinism and avoid blocking I/O during Regular Trading Hours (RTH) order slicing, the reporting pipeline uses an **asynchronous, polyglot event-driven architecture over NATS JetStream**:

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
│                                      │                                  │
│               ┌──────────────────────▼───────────────────────┐          │
│               │   Background Tokio NATS Publisher            │          │
│               │   (rmp-serde MessagePack -> JetStream)       │          │
│               └──────────────────────┬───────────────────────┘          │
└──────────────────────────────────────┼──────────────────────────────────┘
                                       │
                         [ NATS JetStream Subjects ]
                     telemetry.tca.{root_symbol}.{event}
                                       │
┌──────────────────────────────────────▼──────────────────────────────────┐
│                  C# MANAGEMENT & REPORTING SERVER (.NET)                │
│                                                                         │
│  1. NATS JetStream BackgroundService (NATS.Net + MessagePack-CSharp)    │
│        └──► Idempotent Batch Upserts to PostgreSQL (Npgsql)             │
│  2. EOD Reconciliation HostedService (16:15 ET Cron / Quartz)           │
│        └──► StoneX / Rithmic PnL Sync & Flat Compliance Verification    │
│  3. Reporting & Analytics Engine (C# Services + SQL Views)              │
│        └──► Monthly Investor Tear Sheets (PDF) & Internal TCA Reports   │
└─────────────────────────────────────────────────────────────────────────┘
```

### Core Design Principles
1. **Fire-and-Forget Rust Hot Path:** The Rust strategy/slicer thread pushes lightweight `TelemetryEvent` structs into a bounded `crossbeam` channel. A dedicated Tokio background task serializes events with `rmp-serde` (MessagePack) and publishes them to NATS JetStream.
2. **Durable JetStream Buffering:** Using a NATS JetStream stream (`TELEMETRY_TCA` with `WorkQueue` or `Limits` retention) guarantees that if the C# Management Server is restarted or deployed mid-day, zero execution telemetry events are lost.
3. **Immutable Event Sourcing:** Never overwrite order or fill states in place. Store immutable parent signals, child slices, and daily NAV snapshots in PostgreSQL so any historical report can be recomputed deterministically.
4. **C#-Native Analytics & PDF Generation:** Keep all heavy statistical aggregation, correlation matrices, and institutional PDF tear-sheet rendering inside the C# Management Server where .NET reporting libraries excel.

---

## 2. Polyglot NATS Contract (Rust Producer ↔ C# Consumer)

Both services share an identical MessagePack wire schema over NATS subject hierarchy `telemetry.tca.<root_symbol>.<event_type>` (e.g., `telemetry.tca.ES.signal_triggered`).

### 2.1 Rust Telemetry Structs (`rmp-serde` + `serde`)

```rust
use serde::{Deserialize, Serialize};
use uuid::Uuid;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "SCREAMING_SNAKE_CASE")]
pub enum EmaRegime {
    Bullish,    // 5m EMA(20) > EMA(50) > EMA(200)
    Bearish,    // 5m EMA(20) < EMA(50) < EMA(200)
    Rangebound, // Intertwined / non-aligned EMAs
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "SCREAMING_SNAKE_CASE")]
pub enum SignalIntent {
    Entry,
    Exit,
    FlattenEod,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(tag = "event_type", rename_all = "snake_case")]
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

### 2.2 C# Telemetry DTOs (`MessagePack-CSharp` / `System.Text.Json`)

```csharp
using MessagePack;

namespace ManagementServer.Contracts.Telemetry;

[MessagePackObject(keyAsPropertyName: true)]
[Union(0, typeof(SignalTriggeredEvent))]
[Union(1, typeof(SliceSentEvent))]
[Union(2, typeof(SliceFillUpdateEvent))]
[Union(3, typeof(ParentCompletedEvent))]
[Union(4, typeof(EodFlatConfirmedEvent))]
public abstract record TelemetryEventBase(string EventType);

[MessagePackObject(keyAsPropertyName: true)]
public sealed record SignalTriggeredEvent(
    Guid SignalId,
    string TradingDate,
    string Symbol,
    string RootSymbol,
    short Side,
    string Intent,
    int TargetQty,
    ulong TriggerTsNs,
    double ArrivalBid,
    double ArrivalAsk,
    uint ArrivalBboSize,
    double Atr14_5m,
    string EmaRegime
) : TelemetryEventBase("signal_triggered");

[MessagePackObject(keyAsPropertyName: true)]
public sealed record SliceSentEvent(
    Guid SliceId,
    Guid SignalId,
    string RithmicOrderId,
    int SliceSeq,
    ulong SentTsNs,
    int OrderQty,
    double LimitPrice,
    double BboBidAtSend,
    double BboAskAtSend
) : TelemetryEventBase("slice_sent");

[MessagePackObject(keyAsPropertyName: true)]
public sealed record SliceFillUpdateEvent(
    Guid SliceId,
    Guid SignalId,
    ulong? AckTsNs,
    ulong FillTsNs,
    int FilledQty,
    double AvgFillPrice,
    double CommissionFee
) : TelemetryEventBase("slice_fill_update");

[MessagePackObject(keyAsPropertyName: true)]
public sealed record ParentCompletedEvent(
    Guid SignalId,
    ulong LastFillTsNs,
    int FilledQty,
    double? FillVwap,
    double TotalCommission,
    double? RealizedPnlGross,
    string Status
) : TelemetryEventBase("parent_completed");

[MessagePackObject(keyAsPropertyName: true)]
public sealed record EodFlatConfirmedEvent(
    string TradingDate,
    string RootSymbol,
    ulong FlatTsNs,
    int NetPosition
) : TelemetryEventBase("eod_flat_confirmed");
```

*(Note: Configure `rmp_serde::to_vec_named(&event)` on the Rust side so MessagePack encodes map keys by field name, matching `keyAsPropertyName: true` in C# cleanly.)*

---

## 3. Database Schema Design (PostgreSQL)

Implement these three core tables in PostgreSQL. **Populating these tables from the first live `ES` trade ensures historical Arrival Price data is never lost.**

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
Populated automatically by the C# Management Server at **4:15 PM ET** each trading day after all RTH flatten windows complete.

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

Store static contract parameters in a C# configuration record (`IOptions<Dictionary<string, InstrumentSpec>>`) and/or PostgreSQL reference table so TCA tick conversions and compliance cutoffs are computed consistently across all four futures markets:

| Root Symbol | Contract Name | Exchange | Tick Size | Tick Value ($) | Point Value ($) | RTH Flatten Window (ET) | Hard Flat Cutoff (ET) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **`ES`** | E-mini S&P 500 | CME | `0.25` | `$12.50` | `$50.00` | `15:55 - 16:00` | `16:00:00` |
| **`ZN`** | 10-Year T-Note | CBOT | `0.015625` (`0.5/32`) | `$15.625` | `$1,000.00` | `14:55 - 15:00` | `15:00:00` |
| **`CL`** | WTI Crude Oil | NYMEX | `0.01` | `$10.00` | `$1,000.00` | `14:20 - 14:30` | `14:30:00` |
| **`GC`** | Gold Futures | COMEX | `0.10` | `$10.00` | `$100.00` | `13:20 - 13:30` | `13:30:00` |

---

## 5. Mathematical Definitions & Report Modules (C# Analytics Layer)

The C# Management Server computes five standardized institutional report modules from PostgreSQL.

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
* **RTH Intraday Bucket Breakdown:** Convert `trigger_ts_ns` to `America/New_York` (via `TimeZoneInfo` / `NodaTime`), group into 30-minute intervals (`09:30–10:00`, `10:00–10:30`, ..., `15:30–16:00`), and report PnL and average slippage per bucket to verify clean execution during staggered unwind windows.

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

When core Rust trading engine development is complete, implement this reporting subsystem in three incremental sprints:

### Sprint 1: Rust NATS Telemetry Emitter & C# JetStream Ingestor (1–2 Days)
* **Rust Trading Engine Tasks:**
  1. Add `TelemetryEvent` enum to the shared Rust domain crate (`rmp_serde::to_vec_named`).
  2. Wire a non-blocking `crossbeam_channel::bounded(16_384)` into `ParentOrderSlicer` and the Rithmic `OrderPlant` handler.
  3. Spawn a Tokio background publisher pushing serialized MessagePack payloads to NATS JetStream (`telemetry.tca.<root_symbol>.<event>`).
* **C# Management Server Tasks:**
  1. Provision a NATS JetStream durable consumer (`NATS.Net` NuGet package) inside a .NET `BackgroundService`.
  2. Deserialize incoming MessagePack frames (`MessagePack-CSharp`) and execute idempotent `INSERT ... ON CONFLICT` batch upserts into PostgreSQL via `Npgsql`.
* **Acceptance Criteria:** Live or paper trades in `ES` flow seamlessly from Rust over NATS into C# and populate `parent_signals` and `child_slices` with zero hot-path latency impact.

### Sprint 2: C# EOD Reconciliation & Compliance Job (2–3 Days)
* **C# Management Server Tasks:**
  1. Configure a scheduled background job (via `Quartz.NET` or `PeriodicTimer` anchored to `America/New_York` via `NodaTime`) running at **16:15 ET** Monday–Friday.
  2. Reconcile PostgreSQL `parent_signals` / `child_slices` totals against Rithmic's PnL Plant / StoneX daily statement summary (verifying exact commissions, exchange/NFA fees, realized PnL, peak margin used, and `net_position == 0`).
  3. Insert verified per-ticker and `PORTFOLIO` rows into `daily_sleeve_nav`.
  4. Dispatch an automated EOD compliance summary (alerting immediately if `eod_flat_verified` is ever `FALSE`).
* **Acceptance Criteria:** `daily_sleeve_nav` balances to the penny against StoneX daily statements.

### Sprint 3: C# Automated Investor Tear Sheet & TCA Generator (3–4 Days)
* **C# Management Server Tasks:**
  1. Implement SQL views and C# analytics services (`MathNet.Numerics` for Sharpe, Sortino, drawdown, and correlation matrices) for Modules 1–5.
  2. Build an automated PDF/HTML exporter (using **QuestPDF** or Razor templates + Playwright/WeasyPrint) exposed via a Minimal API endpoint (`POST /api/reports/tearsheet`) and monthly scheduler:
     * **Internal Quant/TCA Report:** Clip-size slippage curves, `IOC` fill completion rates, 5-min EMA regime profit factors, and backtest-vs-live drift.
     * **External Investor Tear Sheet (PDF):** Monthly return matrix, Sharpe/Sortino/Calmar ratios, drawdown chart, cross-asset correlation matrix, and margin utilization summary.
* **Acceptance Criteria:** One-click or scheduled generation of investor-ready PDF tear sheets and internal TCA diagnostics directly from the C# Management Server.

---

## 7. Recommended C# Management Server Repository Structure

```text
ManagementServer/
├── src/
│   ├── ManagementServer.Api/                 # ASP.NET Core Minimal API + Quartz scheduler
│   │   ├── Endpoints/
│   │   │   └── ReportEndpoints.cs            # GET/POST endpoints for Tear Sheets & TCA JSON/PDF
│   │   └── Program.cs
│   ├── ManagementServer.Contracts/           # MessagePack DTOs mirroring Rust TelemetryEvent
│   │   └── Telemetry/
│   │       └── TelemetryEvents.cs
│   ├── ManagementServer.Infrastructure/      # NATS JetStream consumer + Npgsql repositories
│   │   ├── Migrations/
│   │   │   └── 001_init_tca_and_nav.sql
│   │   ├── Messaging/
│   │   │   └── TcaTelemetryConsumer.cs       # NATS.Net JetStream BackgroundService
│   │   └── Persistence/
│   │       └── TcaRepository.cs              # Idempotent Npgsql batch upserts
│   └── ManagementServer.Reporting/           # Financial math, TCA & PDF Tear Sheet builder
│       ├── Analytics/
│       │   ├── PerformanceMetrics.cs         # Sharpe, Sortino, MDD, Calmar, Correlations
│       │   ├── TcaAnalyzer.cs                # Implementation shortfall & clip-size buckets
│       │   └── RegimeAttribution.cs          # 5-min EMA regime & intraday bucket queries
│       └── Exporters/
│           └── InvestorTearSheetPdf.cs       # QuestPDF institutional tear sheet layout
└── tests/
    └── ManagementServer.Reporting.Tests/     # Unit tests verifying financial math & MessagePack parity
```
