# ES Daily immutable strategy snapshots and shared C# workflow — specification

**Revision:** 1.6 — ordered RAM source, material financial durability and independent exits; derived from design revision 1.6; bridge 2.6.  
**Status:** Draft for review; requirements are not implementation or qualification evidence.  
**Controlling design:** [ES Daily strategy snapshot design 2.2](ES-Daily-Strategy-Data-Snapshot-Draft-Design-v0.1.md), including its Strategy Router amendment; existing bridge financial requirements remain in force. Earlier design hashes below identify historical revisions only.
**Scope:** Four ES futures strategies, Daily horizon; shared C# Development and isolated backtesting implementation.  
**Change boundary:** This document only. No application code, configuration, schemas, services, tests or backtests change. Preserve DR1, the current environment and original research evidence. This document does not start implementation or create a replacement accepted reference.

## Current afternoon policy adoption and qualification boundary

The adopted new-entry windows are Morning Bull/Morning Bear **09:30–11:00**, Afternoon Bull Fade **13:30–15:00**, and Afternoon Bear Extension **13:30–15:45 continuously**, in America/New_York, start inclusive/end exclusive and clipped by the session calendar. Regular flatten remains **15:45**, with the existing shortened-session cutoff. Morning Bear DD1750 and the selected Morning Bull stop policy are unchanged; no EMA exit is adopted.

The router evaluates at most one selected strategy. During 13:30–15:00, each afternoon candidate uses its own native DC/EMA clock: two qualifying candidates produce **AMBIGUOUS_SELECTION**, one visible routing error, zero workflow dispatches and zero orders. There is no invented priority. Confirmed open/pending financial ownership still takes precedence over new-entry selection; an existing position is managed by its owning strategy outside its entry window. Exits remain independent.

[The adopted raw-tick research study](D:/IFM/Backtesting/Research/afternoon-bull-1330-1500-bear-1330-1545-raw-2024-26-v1/report.md) reports **428 trades / $51,438.56 net** on 482 comparable sessions; 17 original exclusions remain excluded. All 73 Morning Bear trades are unchanged. Historical research skips conflicting same-observation offers (none occurred here); runtime ambiguity is an explicit routing error, not two dispatches. Research results are not Application/Development or financial admission evidence.

Current authoring uses `ES.Daily.EntryWindows.BullFade1330-1500.BearExtension1330-1545.v2`. Historical split publications remain readable without normalization. Bear signals and opportunity deadlines use the captured continuous window, normal TTL and flatten cutoff: 15:00 neither expires nor resets a continuous-window opportunity. A new immutable publication/configuration revision is required; old versions/hashes, prepared data and accepted package identities must never be rewritten. See [IN04 status and cold publication requirements](ES-Daily-IN04-Live-Source-Binding-Status-v1.md).

This current amendment governs older source-inventory descriptions below, including historical split windows, DD2000, 15:55 and legacy fanout labels. It does not relabel their original receipts as qualification of this changed candidate. Preserve DR1/SB1/V33/V8 and R24. Development and financial execution stay stopped; full crash recovery remains deferred.

**Revision 1.1 changes:** Addresses all five specification-review gaps. Preserves original numeric representations and evaluator semantics; limits no-replay restrictions to strategy-derived execution while retaining existing financial-owner recovery; defines explicit profile effect permissions and a fail-closed handoff boundary; replaces blanket gate dependencies with profile-specific qualification; and specifies identity/encoding/version compatibility plus legal operator/result combinations. These are documentation requirements, not completed implementations or passing evidence. Best-effort realtime evaluation, unconditional immutable capture, no operational strategy replay and deferred new financial resilience remain unchanged. The controlling design remains revision 1.2; no implementation plan is created here.

**Revision 1.2 governing change:** The user approved ITI and price observations as in legacy research. SRC-04–08 extend the source contract without changing the strategy calculations, first-event timing or financial authority boundary. Existing ITI identities remain valid. All admitted price-observation triggers receive the same four snapshots and twenty operator records required by SCP-01; older ITI-only wording does not exclude them. Preserve [specification revision 1.1](ES-Daily-Strategy-Data-Snapshot-Specification-revision-1.1-archive.md), SHA-256 `dc55fbf0d2e5a1f20a6055ceefbc81e60efbe8f20d2774e5e9016fb3e7ee441c`. Development and financial lifecycle tests remain stopped.

**Revision 1.3 governing change:** The user approved one shared serialized dispatcher for ITI and price-milestone entry events, with independent exits. SRC-09–12 govern this operational boundary without changing entry/exit calculations or adding financial resilience guarantees. Preserve [specification revision 1.2](ES-Daily-Strategy-Data-Snapshot-Specification-revision-1.2-archive.md), SHA-256 `bcd5120db908cf3ff0c516a7e0045c1187d0b73affd431290ed08d0bb7b65da7`. Isolated implementation/research tests are authorized; Development and financial lifecycle tests remain stopped.

**Revision 1.4 governing bridge change:** BRG-01–BRG-14 specify the alternate in-memory source/protection/financial contract. They supersede journal-before-ACK assumptions for the new route, not the actual semantics of legacy receipts. All strategy/exit economics remain unchanged. [Exact prior specification](ES-Daily-Strategy-Data-Snapshot-Specification-revision-1.3-archive.md), SHA-256 `213879dc6a2d4e8615920a75c7eb1f84fdfe260a3eaa9b97e0bbc9b52381f2cf`. This update is documentation only; no new source/financial profile is implemented or qualified.

## 1. Normative scope and boundaries

`MUST`, `MUST NOT` and `SHALL` are mandatory requirements. A requirement can be qualified only by retained evidence for its stated scope. Names below are proposed contracts, not claims that corresponding classes, events, tables or enums already exist.

| ID | Requirement |
|---|---|
| SCP-01 | During healthy operation, the router SHALL return None, one selected strategy, or Routing Error. Selected events receive one immutable strategy snapshot and every actually processed operator decision through the first terminal outcome; no fabricated later decisions. None is logged without a workflow row; Routing Error is displayed and persisted as such. |
| SCP-02 | The router owns approved time-window/native-wave/EMA selection and financial ownership gates. Snapshot construction for a selected route SHALL capture readonly facts without additional eligibility validation; remaining operator decisions use that snapshot. |
| SCP-03 | Evaluation SHALL be best effort realtime. Failure may lose an entry, an uncommitted snapshot or reporting records. No stronger delivery, durable precommit journal, generation/snapshot outbox or persistence-before-evaluation gate is required. |
| SCP-04 | No operational strategy replay, stale-intent backlog, restart completion, old-signal retry or catch-up entry is permitted. Strategy-state rehydration and strategy read-model rebuild SHALL NOT run strategy stages or issue financial commands. This does not disable existing financial-owner recovery of already durable financial work; REC-01/02 define that boundary. Explicit isolated historical testing is permitted. |
| SCP-05 | A committed snapshot and canonical terminal decision SHALL be immutable. Later source/configuration/financial changes MUST NOT revise their economic meaning. |
| SCP-06 | Financial orders, fills, fees, cash, positions and close outcomes SHALL continue through the real existing financial owners and their durable contracts. Strategy evidence is neither permission to spend nor proof of submission. |
| SCP-07 | A new general broker/risk resilience protocol, universal exactly-once/exit guarantees and multi-contract drawdown scaling remain deferred. BRG requires the minimum alternate source/protection adapter, existing material financial durability and scoped recovery compatibility for integration; it does not create a second order protocol. Healthy lifecycle tests MUST NOT be described as general outage proof. |
| SCP-08 | Options, Weekly/Monthly workflows, new entry filters, ML deployment and a Rust strategy port are excluded. Future ML calibration is a research TODO only. |

**REC-01.** Existing durable financial recovery remains owned by the current order/submission/fill/accounting owners under their existing contracts. It may reconcile or complete an already recorded financial operation, including an existing supported broker retry using the original financial identity. It MUST NOT reconstruct a new entry from a strategy snapshot, rerun strategy eligibility or treat a missing strategy receipt as evidence that no order exists. This specification adds no new financial recovery protocol or guarantee.

**REC-02.** Recovery inventory and qualification SHALL distinguish (a) strategy event/projection rebuild, which has no financial effects, from (b) current financial recovery with its own durable operation identity, source evidence and permitted effects. Disabling strategy replay MUST NOT disable (b). Existing financial effects continue to be displayed even when strategy reporting is incomplete. Interrupted-run cleanup SHALL first account for outstanding financial work and follow existing safe retirement rules; unsettled owned resources are retained/flagged for inspection, not deleted to achieve a clean test result.

## 2. Runtime ownership and entry contract

**RUN-01.** The session/market owner SHALL maintain ordered measurements, detector facts and preparation references. It MUST NOT approve eligibility before invoking the workflow. Producers own basic source/numeric integrity, observation completion, warmup and incremental calculations; operators own contextual applicability and economic decisions. Capture copies producer statuses without validating them.

**RUN-02.** A shared `EvaluateEsDailyStrategySnapshotCommand` SHALL carry the immutable target snapshot, evaluation/trigger identity, clock/provenance metadata and declared immutable prior-result/group/consumption context. Live routing and the supplied-snapshot profile SHALL enter the same C# workflow and five operator implementations. A test-only evaluator, preapproved session decision, injected stage success or calculator-only route cannot qualify this contract.

**RUN-03.** The technical reporting scope and operator reporting wrappers SHALL initialize without business parameter datasets, active assignment, market history, account or broker readiness. Preparation SHALL run asynchronously, independently of entry activation. Technical registration/capture/transport failure may prevent evaluation and SHALL be diagnosed best effort; it MUST NOT be represented as business NoTrade.

**RUN-04.** Each operator SHALL receive a typed read-only projection of the same snapshot identity and prior immutable results. Economic reads are limited to those values and declared group/consumption inputs. No mutable latest quote, session head, indicator, calendar, history or operator parameter lookup is allowed. Ordinary event/persistence, orchestration and financial authority access remain permitted by role.

## 3. Technical identities and source trigger coverage

| Identity | Canonical components and constraints |
|---|---|
| Evaluation key | `(identity version, environment/run namespace, EvaluationScopeId, OriginalTriggerId, StrategyCode, Daily)`. Business assignment/account readiness MUST NOT define the technical scope. |
| EvaluationId / SnapshotId | Deterministically derived from the evaluation key, using a versioned canonical encoding; domain tags SHALL distinguish the two IDs. Same trigger redelivery/restart does not allocate another opportunity. Snapshot content hash is separate from identity. |
| Group key / GroupId | `(EsDailySelectionGroup.v1, environment/run namespace, EvaluationScopeId, OriginalTriggerId)`. Strategy, contract, session, source ordinal, policy and capture time are not key components. |
| Live opportunity key | `(EvaluationScopeId, contract, value date, detector DC/wave identity, StrategyCode)` within the isolated environment/run. Policy revision and afternoon window number are evidence, not new opportunities. |
| Research opportunity key | Versioned source lineage, contract/session, exact strategy policy, detector clock/wave/DC, and original trigger/crossing/extension observation. Independent of run IDs, generated workflow IDs, actual fills and execution times/prices. |

**ID-01.** Canonical key encodings SHALL be domain-tagged, ordered typed tuples with unambiguous length/value encoding. Identity/hash encoding SHALL be versioned and language-neutral, with fixture vectors published before implementation qualification. Missing business metadata MUST NOT cause a new evaluation/group identity.

**SRC-01.** Initially map `FuturesItiSignalGeneratedCompleteEvent` for ES with `EntityId.TimePeriod=Daily`, using `completed.CommandId` as OriginalTriggerId and retaining `completed.Id` as publication evidence. Include every represented native mode/trend, DC, extension, extreme/trending, bullish/bearish and out-of-window publication through one route. The analysis bridge SHALL reference that evaluation rather than start another executable workflow.

**SRC-02.** Preserve original payload/hash, source epoch/ordinal and event type. Missing/conflicting technical trigger identity is a transport incident; do not invent a second trigger. Identical duplicates recognized by live state or committed evidence SHALL NOT reevaluate; conflicting payloads SHALL NOT overwrite the original. Recovery/catch-up delivery SHALL NOT count as a fresh live trigger.

**SRC-03.** Inventory actual publications and prove causal coverage of Bull 0.15T/0.25T, Bear half-threshold, both first extensions and window boundaries. General ITI publication does not automatically prove both detector clocks are covered. Link the trigger to the detector checkpoint through its original ordinal. Missing coverage is a compatibility blocker, not permission to interpolate, backdate, emit unapproved synthetic triggers, run every raw tick through all operators or execute a later missed crossing.

**SRC-04.** Every original raw observation SHALL update the normal native ITI/wave/price-volume/monitoring facts in original order. Preserve every actual ITI publication, including both clocks at one row. When an existing first Bull 0.15T/0.25T or Bear half-threshold source tuple is first recorded at the current ordinal and no actual ITI already covers that observation, emit one fact-only price-observation trigger containing all simultaneous first-crossing facts. No eligibility, window, enabled-state, guard, preparation, capacity or account decision may suppress it. Do not invoke all five operators on every nonmilestone tick.

**SRC-05.** Normal and historical source ingestion SHALL reuse the same pure fact extraction/coalescing semantics and the same C# workflow. Afternoon first extensions SHALL retain the exact original native event meaning and ordering; do not substitute a different raw threshold touch. Existing jump-to-extension, replacement, first-crossing, shared-capacity and missed-event precedence remain unchanged. No expected legacy signal row, accepted outcome or future price may be a runtime trigger input.

**SRC-06.** A price-observation trigger SHALL have an explicit source kind, real source epoch/ordinal/event-time tuple, full retained source identity and its own publication/technical trigger identity. It MUST NOT borrow or fabricate an ITI command/publication ID or invent ITI mode/trend evidence. Preserve existing ITI identity encoding; new producer identities must retain an explicit source-key mapping and duplicate/conflict checks without truncating version-1 evaluation/snapshot identities. Research publication availability remains explicitly modeled where historical live receipts are absent.

**SRC-07.** Admitted price-milestone and ITI triggers SHALL use the same serialized router, selected immutable snapshot and actual processed-decision prefix defined by SCP-01. They do not fan out to four strategies.

**SRC-08.** Qualification SHALL cover the actual December 4 raw crossing at row 112351 without a native ITI, both morning crossing families, genuine afternoon extension semantics, simultaneous crossing/jump precedence, multiple ITIs at one observation, extra-observation coalescing, incomplete source prefixes, duplicate/conflicting source identity and no-replay behavior. Prove same-C# decisions and available legacy candidate/trade/economic observables for four full diagnostic sessions before the declared 499-session corpus. Preserve full source/snapshot/operator/prepared/simulation linkage; technical stops, missing decisions or unclassified differences cannot pass as valid No Trade or parity.

**SRC-09.** Both admitted source kinds SHALL share one bounded volatile single-consumer entry dispatcher for the ES/Daily trading scope. Capture the immutable four-target group before enqueue. At most one trigger batch may execute in that scope; await all its four coordinated five-stage pipelines before starting the next. Record admission/in-flight/completion evidence proving no overlap. Different source-kind workers or a duplicate-registration lock alone do not qualify serialization. Isolated run scopes may remain independent.

**SRC-10.** Preserve source kind, original row/ns and arrival/admission order through the queue. No late live observation may be backdated into an executable historical entry. Pending work SHALL be bounded, removed from the queue when read, and never persisted/retried/replayed as strategy intent. Overflow, expiry, cancellation and shutdown/join behavior SHALL be explicit and observable without forged business NoTrade. Shared full-key/fingerprint deduplication and opportunity compare-and-mark SHALL prevent conflicting re-delivery or duplicate entry. Normal coalescing requires actual same-observation ITI publication evidence; a shadow detector flag is insufficient.

**SRC-11.** Financial raw-source acceptance and open-position protection SHALL not enqueue through or await this entry dispatcher. Every relevant delivered raw price still updates trailing-stop/high-water/target/drawdown/native-exit observations. Scheduled exits retain their independent clock responsibilities. No source-fact lock may be held across strategy completion. A deterministic research iterator may await its current logical-row result to preserve the original next-record simulation, but its exit kernel remains outside the dispatcher and runs before entry capture for every delivered raw row. Existing broker/financial-owner durability and recovery remain unchanged; this requirement adds no new resilience guarantee.

**SRC-12.** Focused qualification SHALL interleave actual ITI and price-observation groups and prove shared FIFO/admission order, maximum in-flight batch count one, immutable capture before queue delay, four snapshots/twenty actual records, and preserved within-batch group coordination. Block entry execution and independently deliver raw prices that update/trigger an existing position's exit; prove financial/source handling continues. Cover same-key duplicates/full-key conflicts, recovery/unknown rejection, coalescing provenance, bounded overflow/expiry, cancellation/shutdown join, and no restart replay. Then verify all four research strategies through the same dispatcher and C# workflow, comparing exact trades and source rows rather than P&L alone.

### 3.1 Version 1 identity encoding

**ID-02.** Version 1 derived identities are opaque text, not truncated UUIDs. Compute the established SHA-256 digest of the canonical ordered list specified below and append its 64 lowercase hexadecimal characters to the indicated prefix. Original trigger UUID is lowercase hyphenated UUID text; namespace/scope are exact case-sensitive registered strings without implicit trimming, Unicode normalization or locale conversion. Scope registration SHALL prevent accidental spelling aliases; unknown scope remains a technical routing incident. Existing UUID-only contracts require an explicit lossless mapping/adapter or schema change, not truncation or a second opportunity identity.

| ID | Prefix | Ordered list of canonical string values |
|---|---|---|
| EvaluationId | `esdaily.eval.v1:` | `EsDailyEvaluation.v1`, namespace, EvaluationScopeId, OriginalTriggerId, StrategyCode, `Daily` |
| SnapshotId | `esdaily.snapshot.v1:` | `EsDailySnapshot.v1`, namespace, EvaluationScopeId, OriginalTriggerId, StrategyCode, `Daily` |
| GroupId | `esdaily.group.v1:` | `EsDailySelectionGroup.v1`, namespace, EvaluationScopeId, OriginalTriggerId |

These lists use WIRE-01 encoding, not delimiter concatenation. The fixed StrategyCode values are `MorningBull`, `MorningBear`, `AfternoonBullFade`, `AfternoonBearExtension`. Identity strings SHALL be preserved in events, PostgreSQL and UI/API links. Event IDs, decision IDs and source stream positions retain the existing event framework's identities; they MUST NOT be substituted for these evaluation/group keys. Snapshot hash covers snapshot content under DAT-04/WIRE-01, not just this identity list.

## 4. Immutable snapshot schema

### 4.1 Common field representation

**DAT-01.** Every business field or coherent section SHALL carry `{status, value, sourceReceipt, reason}`. Status is `Present`, `NotObserved`, `NotAvailableAtCapture`, `NotCaptured` or `SourceFault`. Present zero is a value. `NotObserved` requires a producer watermark proving the event has not occurred; null alone is insufficient. Missing reason/source evidence remains explicit. `Present` does not certify contextual usability.

**DAT-02.** Only generated technical identity, supported target/horizon and schema representation are structural capture prerequisites. Mandatory business values MUST NOT be enforced in constructors, serialization or a snapshot-admission validator. Nonfinite/invalid producer numbers SHALL be retained as typed diagnostic/raw evidence instead of breaking serialization or becoming zero. Operational inability to encode/deliver remains a technical incident.

**DAT-03.** Capture numeric values losslessly in their original declared type and units under NUM-01–04. Decimal money and exact tick prices SHALL remain exact; existing binary floating-point indicator/ratio values SHALL NOT be rounded into decimal approximations that change comparisons. Prices retain executable tick counts where applicable. Original exchange nanoseconds and ordinals remain exact integers. UTC timestamps, exchange timezone and clock domain SHALL be separately identified; database timestamp rounding MUST NOT replace canonical nanosecond evidence.

**DAT-04.** Hash the versioned typed canonical bytes defined by WIRE-01 with the established SHA-256 implementation. The outer snapshot hash field and transport framing are excluded; immutable snapshot identity, capture evidence, typed numeric values and retained extension content are included. Decimal normalization SHALL never pass through binary floating point; original float bits are preserved separately as that field's actual representation. Do not hash PostgreSQL JSON or display strings. Deep-freeze collections/references; deterministic vectors are required. Binary source blobs retain their own hashes.

### 4.2 Common envelope and consumer contracts

| Section / fields | Consumer obligation |
|---|---|
| `Identity`: schema/encoding versions, EvaluationId, SnapshotId/hash, StrategyCode, Daily, namespace/scope, trigger/publication IDs and kind, correlation/causation, builder version | Every request/result SHALL preserve these links. Business metadata may be absent. |
| `ObservationCut`: original signal-created UTC, exchange event ns, original persisted CreatedOn, actual generation/receive/capture times, source epoch/ordinal, session revision, knowledge cut, producer observed/calculated/available times and clock domains | Regime establishes applicability; all stages retain causal evidence. No later-head substitution. |
| `InstrumentSession`: contract and rollover receipt/effectivity, value date, calendar/version, timezone, RTH and holiday/shortened-day facts, target windows, flatten, tick/multiplier/currency | Regime uses time/session; Composition uses exact instrument. No hardcoded dated ES contract. |
| `Trigger`: original price/size, mode/trend, source/dataset/publisher, payload hash and checkpoint receipts | Regime/Selection distinguish original general ITI facts from target detector facts. |
| `Wave`: clock/policy/checkpoint, wave/direction/DC identity, DC time/ordinal/price/threshold/RTH fact, replacement facts, crossings/extensions | Regime/Selection use the selected target payload in §5. |
| `DcIndicators`: EMA20/50/200, cohort identity/end, completion/availability, warm/valid status and original receipts; DC ATR/threshold derivation | Regime qualifies DC EMA evidence at DC time; Selection consumes locked threshold/features. |
| `Market`: ES bid/ask/sizes or evidenced spread, last trade, observation times/sequences, feed generation/continuity/health, current ATR14/cohort where required, event intervals/coverage | Market owns contextual suitability/readiness, including only the effective profile's requirements. |
| `ResolvedStrategyConfiguration`: target rules, enabled/effective status, exact bundle/policy hashes, freshness/cohort/clock-skew/calendar settings, guard/filter applicability, construction/pricing/rounding/cost/risk/funding/quantity policies | Values SHALL be resolved once, not independently fetched by each operator. Missing required settings are ConfigurationUnavailable on an active path. |
| `CatalogAssignment`: strategy/deployment/variant/product IDs, capability versions/hashes, assignment scope/revision/effectivity, permitted wave regime, Buy/Sell/ES/Futures permissions | Selection/Composition/Risk SHALL use exact authorized bindings; no generic short=Down assumption. |
| `Preparation`: kind, target month/session, algorithm/schema/version/hash, lineage/cutoff, roster/counts, calculation/publication receipts and availability | Selection consumes only relevant target preparation; no synchronous preparation in capture/operator. |
| `FinancialObservation`: observed cash/funding, exposure, positions, pending-opening/consumption receipts, limits, account/grant/owner revision and observation time | Risk assesses against captured facts. Real admission SHALL independently use current authoritative financial state. |
| `Provenance`: Recorded or SyntheticControlled; actual derivation/model identity and immutable segment manifests | Synthetic facts MUST NOT impersonate real source receipts, financial authority, expected outcomes or production evidence. |

**DAT-05.** Capture the source view through the signal-generating ordinal and independent producer views at the declared knowledge cut. If exact context is unavailable, freeze that absence. Capture SHALL NOT wait for readiness, repair history, scan raw data or load later values. Independent systems are not implicitly transactional.

**DAT-06.** Embed bounded scalar data/configuration and exact immutable derivation references, not six months of raw ticks. Every reference SHALL remain resolvable for the decision's supported lifetime. Operators SHALL not scan those archives on the hot path; original scalar measurements/receipts are their decision inputs. Later arrivals belong only to new trigger snapshots.

### 4.3 Freshness ownership

| Evidence | Contextual owner / reference time |
|---|---|
| Applicability | Regime; original signal creation semantics SHALL be original causative market-event time, with exact exchange ns retained. Timestamp conflict yields unavailable applicability, not guessed processing time. |
| DC EMA | Regime; completed cohort and availability at DC. Historical DC evidence does not become invalid merely because later triggers have newer bars. |
| Locked T / guard features | Producer-derived at DC; Selection reads that original derivation and month/history fence, never recalculates from latest ATR/VWAP. |
| Quote/trade/feed | Market; captured event/availability times, generation and coverage against trigger/knowledge cut. |
| Current ATR | Market; completed five-minute cohort required by the effective profile, positive/warm/valid. Morning Bear numeric >=10 comparison belongs only to Selection. |
| Economic events | Market; authoritative coverage and blackout policy valid at the cut. No per-signal download. |
| Pressure/history | Selection; exact recent/baseline windows and prior-session fence. |
| Composition reference quote | Composition reuses snapshot and Market result; executable live authority checks remain downstream. |

**TIM-01.** Configuration SHALL explicitly include `SignalMaximumAge`, `QuoteMaximumAge`, `LastTradeMaximumAge`, `FeedStatusMaximumAge`, `FutureClockSkew`, `CompletedCohortPolicy`, `CalendarCoveragePolicy` and coverage limits where used. Values SHALL come from the effective versioned profile; this specification invents no replacement limits. Missing active-path limits produce ConfigurationUnavailable. Cohort policy SHALL identify the five-minute interval and boundary allowance, including the inspected one-second preceding-cohort allowance only when selected by that policy.

**TIM-02.** Preserve truthful physical calculation timestamps even when slightly before exchange bar end. A producer completion/availability and bounded clock-skew contract SHALL qualify the cohort; do not reintroduce a naked `CalculatedAt >= BarEnd` gate, fabricated times or unlimited stale-cohort reuse.

### 4.4 Numeric fidelity and persisted schema compatibility

| ID | Normative numeric contract |
|---|---|
| NUM-01 | Each Present numeric value SHALL name its original type (`Int64`, `Decimal`, `Float32`, `Float64`), unit and producer/calculator version. Decimal uses an exact normalized base-10 value; integers are exact signed values. Float32/64 use the original IEEE-754 bit pattern, carried in JSON as fixed-width lowercase hexadecimal text, with optional round-trip display text that is not an economic input. No JSON number parser may silently coerce exact integers or float bits. |
| NUM-02 | Operators SHALL use the numeric types, constants, comparison ordering and rounding of the pinned shared C# baseline policy. Preserve ratios/indicators already calculated as double, such as historical failure severity. Do not recompute a supplied ratio from displayed counts or convert the whole workflow to decimal as a serialization change. A deliberate numeric-algorithm correction is a new reviewed calculator/policy identity and explicit research difference. |
| NUM-03 | Tick conversion SHALL occur only at the policy-defined boundary using the declared instrument increment/rounding. Preserve logical prices versus executable ticks, original amount and derived result. Unexpected off-tick/overflow/nonfinite evidence becomes an explicit diagnostic/source status or owning-operator result, never a guessed price or default. NaN/infinity/raw invalid payloads remain diagnostically encodable, never ordered as usable numeric values. |
| NUM-04 | Qualify bit-exact round trips for existing float inputs, exact money/ns/integer round trips, signed zero where supplied, and values immediately below/equal/above every selected threshold. Shared input/policy SHALL preserve the actual decision, not merely lie within an output display tolerance. Pin numerical tolerances only for separately justified comparisons; do not use them to relax economic cutoffs. |

**WIRE-01.** `EsDailyCanonical.v1` is a deterministic typed encoding of the logical payload. Scalar type tags are the ASCII bytes `N` (null), `B` (boolean), `S` (string), `I` (integer), `D` (decimal), `F` (Float64), `f` (Float32), `L` (ordered list), `M` (map). Null is its tag alone; boolean is its tag plus one byte 00/01. Strings are tag + unsigned 32-bit big-endian byte length + exact UTF-8 bytes. Integer/decimal bodies use that same length/text framing after their own tag, with locale-free canonical ASCII numeric text. Integer text has no leading plus/zeros; decimal text is fixed-point, no exponent, no redundant leading/trailing fractional zeros or decimal point, and decimal negative zero normalizes to `0`. F/f are followed by 8/4 original bit-pattern bytes in most-significant-byte-first order, preserving floating-point signed zero and diagnostic payload bits.

Lists/maps use tag + unsigned 32-bit big-endian element/entry count. Lists then encode each value in order. Maps then encode each field name as S and its typed value; field names are unique and ordered by their UTF-8 bytes, independent of locale. Schema declares each field type; no implicit number/string conversion. Absent business values still carry their full status envelope. UTC instants use integer epoch nanoseconds with explicit precision/source evidence; date-only values use fixed `YYYY-MM-DD` strings. Schema/encoding versions and units are payload fields. Duplicate map keys, invalid UTF-8, unrecognized structural tags and unsupported structural versions are technical incompatibilities, never economic NoTrade. Bound sizes/depth using the explicitly qualified transport limits; do not make business completeness a structural limit.

The persisted JSON representation SHALL preserve schema fields, explicit type/status wrappers, exact decimal/integer strings and float-bit strings so canonical bytes can be regenerated without relying on JSON number formatting. Store canonical bytes or a verified lossless representation with the original hash; source events remain authoritative. Elementary fixed vectors are: string `A` → `53 00000001 41`; integer 0 → `49 00000001 30`; decimal 0.00 → `44 00000001 30`; Float64 +0 → `46 0000000000000000`; Float64 −0 → `46 8000000000000000`; empty list → `4c 00000000`; empty map → `4d 00000000`. Spaces are explanatory, not encoded. Full snapshot/identity/status/group vectors with expected bytes, IDs and hashes SHALL be retained as reviewed contract fixtures before contract implementation is accepted.

**WIRE-02.** Snapshot, command, operator-result, group and event payloads SHALL each carry an explicit schema name, major/minor version and encoding version. Initial schemas are the corresponding named contracts in this specification at `1.0`, using `EsDailyCanonical.v1`. Identity key versions remain independently fixed. A consumer SHALL declare supported versions; an unsupported command/snapshot version causes a best-effort technical incident and no financial effect, not a missing-data strategy verdict. Existing committed unknown versions remain preserved and visible as projection incompatibility/lag, not silently discarded or interpreted as NoTrade.

| Evolution | Required compatibility behavior |
|---|---|
| Identical supported schema/encoding | Decode losslessly; verify identity/content; evaluate only a fresh authorized invocation, never event replay. |
| Additive minor diagnostic metadata | Allowed only when existing economic fields/defaults/meaning are unchanged and an explicit compatibility declaration permits it. Preserve unknown extension bytes/values in hashing/storage. A consumer unable to preserve them MUST reject that version technically. |
| New/changed economic field, numeric meaning, status interpretation or required decision behavior | Requires a new major schema and/or reviewed policy/calculator version as appropriate; no implicit default or silent downgrade. Unsupported consumers do not execute. |
| Upcast/read-model migration | Pure lossless compatibility transformation with original schema/content/hash retained. It MUST NOT fabricate historically missing facts, change old snapshots or run strategy/financial commands. Derived display/query values are separately labeled. |

**WIRE-03.** Implementations SHALL publish exact field/type/status definitions for the §4–8 payloads, source-to-field mapping and full byte/hash vectors as versioned contract artifacts satisfying these rules. This is a required contract deliverable before dependent evaluator/storage code is accepted, not permission to invent alternative encodings during those later tasks. Migrations SHALL preserve original source-event identity, snapshot immutability and canonical uniqueness. Any existing storage/transport field unable to carry these identities/types is an explicit compatibility dependency. Logical read-model column names in §8 may be mapped only through a documented lossless mapping.

## 5. Four target payloads and exact economic rules

Common rules: use the resolved session's ES contract; current ES specification is USD, tick 0.25 points, multiplier $50/point. Windows are America/New_York, inclusive start/exclusive end, under authoritative trading/shortened-session calendar. Resolve flatten (current normal 15:55, retained shortened example 12:45), not machine-local time. Current assignment maximum is one ES contract shared across strategies; any effective policy difference requires explicit versioned review.

Retain `ES.ITI.OriginalAsymmetric.v1` native detector semantics and source lineage. Native extension is path-dependent and MUST NOT be replaced by a fixed DC±T price. Bull T is max(completed five-minute ATR14, 10) locked at DC; Bear threshold is 15. Original source order and actual observations govern; never interpolate a fill/crossing.

### 5.1 Morning Bull — STR-MB

Policy `ES.Daily.MorningBull.GuardedEntry.v1`; [09:30,11:00); upward RTH Bull DC; DC EMA20 > EMA50 > EMA200; long.

Payload SHALL carry Bull wave/DC/checkpoint and threshold T; DC EMA cohort; preceding downward DC on the same Bull clock; normalized DC ATR ratio, reversal efficiency, VWAP distance and RTH return; first 0.15/0.25 crossings with original ordinals/times/prices; first-0.15 downside; first extension/replacement facts; five monthly quantiles/manifests; relevant H2 pressure/history; common market/configuration/catalog/financial blocks and prior consumption evidence. Bear clock, VX/options, RSI/ADX/forecast models and trigger-time EMA stack are not dependencies.

| Rule ID | Selection requirement |
|---|---|
| MB-01 | DC features: ATRratio=DC ATR14/T; reversal efficiency=(DC price−preceding-down-DC path low)/absolute movement since that low, zero if denominator zero; VWAPdistance=(DC price−DC RTH VWAP)/T; RTHreturn=(DC price−first RTH price)/T; downside=max(0,DC price−minimum since DC)/T at first 0.15 crossing. Producer SHALL supply versioned scalar derivations. |
| MB-02 | Use preceding six complete calendar months for forecast-month linear Q40 ATRratio/efficiency, Q80 VWAPdistance/RTHreturn, Q60 first-0.15 downside. Missing required samples/history are unavailable, never zero quantiles. |
| MB-03 | Exclude wave if VWAPdistance > Q80 AND RTHreturn > Q80. Otherwise f=0.15 if ATRratio >= Q40 AND efficiency >= Q40, else f=0.25. If f=0.15 and first-0.15 downside > Q60, change to 0.25. Consult downside only on that path. |
| MB-04 | Entry requires later ordinal than DC, this trigger's actual first crossing of DC+fT, price >= level, and no first extension/replacement. Replacement closes old wave first; first extension at/before the same ordinal closes entry before crossing testing. A jump to extension does not invent an earlier entry. |
| MB-05 | Capture downside before deciding f on a crossing; a single observation may cross both fractions. An earlier 0.15 crossing does not preclude a still-current/future 0.25 crossing. A chosen crossing already passed is missed, not retried. Apply continuation pressure at the actual selected crossing. |
| MB-06 | Composition SHALL express actual-fill full-T trail rounded upward to a tick and native upward-extension normal exit. Retain the first tick strictly above DC+T as a separately labeled signal protection reference, never a substitute fixed exit. |

### 5.2 Morning Bear — STR-MBE

Policy `ES.Daily.MorningBear.ATR10.Drawdown2000.v1`; [09:30,11:00); downward RTH fixed-15 Bear DC; DC EMA20 < EMA50 < EMA200; short.

Payload SHALL carry Bear wave/checkpoint/DC; DC EMA cohort; first half-threshold crossing and first downward extension/replacement facts; original signal/current ATR14 cohort and receipts; $2,000 drawdown policy; common blocks and consumption. No Morning Bull quantiles, preceding-down-DC features or H2 pressure/history are entry dependencies.

**MBE-01.** Select only at the first subsequent actual price <= DC−7.5 before first extension/replacement, with signal-time completed five-minute ATR14 >=10. Equality at 10 passes. Market qualifies ATR usability; Selection alone applies >=10. Missing/low ATR at the crossing cannot be cured by later ATR. Extension/replacement on the crossing ordinal prevents entry; do not interpolate a threshold fill.

**MBE-02.** Preserve ATR-based eligibility with no H2 veto, removing the current incidental pressure construction dependency. Composition SHALL express actual-fill/net-opening-cost cash high-water drawdown $2,000 and subsequent native downward-extension normal exit, with no fixed profit-price target. Current one-contract equivalence is 40 points before opening-cost adjustment, not a maximum realized-loss guarantee. Costs/high-water behavior SHALL match qualified existing monitoring semantics; no invented multi-contract scaling.

### 5.3 Afternoon Bull Fade — STR-AFBF

Policy `ES.Daily.AfternoonBull.ExtensionFade.v1`; [13:30,15:00); upward RTH Bull DC with bullish DC EMA stack; first subsequent upward extension; **short** trade in an **Up** wave.

**AFBF-01.** Payload SHALL carry original Bull DC/T/checkpoint, DC EMA cohort, original first upward extension ordinal/time/price, replacement facts, Bull/upward H2 pressure/history, window/flatten, midpoint policy and common blocks. No Morning Bull quantile/downside or Morning Bear ATR>=10 gate is permitted.

**AFBF-02.** Selection requires this exact first extension, later than DC, inside the window and unconsumed, after fade pressure. DC may precede 13:30 within RTH. A first extension before the window is missed; 13:30 does not reset it. Replacement closes the old wave. At 15:00 new entry is not applicable.

**AFBF-03.** Logical target=(DC price+actual extension price)/2. Preserve it exactly; executable short target is floor(logical target/tick)×tick, the first tradable price satisfying price <= midpoint. Example 7363.625 maps to 7363.50 at .25 tick. Composition SHALL preserve raw and executable values plus rule/version, full-T upward-rounded actual-fill trail and distinct wave/order directions. Unsupported/passed geometry produces an explicit failure, not an alternate trade or invented fill.

### 5.4 Afternoon Bear Extension — STR-AFBE

Policy `ES.Daily.AfternoonBear.ExtensionShort.v1`; windows [13:30,15:00) and [15:00,15:45); downward RTH fixed-15 Bear DC with bearish DC EMA stack; short on first downward extension.

**AFBE-01.** Afternoon Bear Extension SHALL use the continuous 13:30–15:45 Eastern entry window, independent of Bull Fade’s 13:30–15:00 window, through a new immutable configuration revision. Historical exact split publications remain supported for reproduction.

**AFBE-02.** Require current first extension later than DC, no replacement/consumption and continuation pressure acceptance. Both signal and entry use the captured continuous window and ordinary opportunity TTL, clipped by flatten. 15:00 does not expire/reset a pre-15:00 continuous-window opportunity; 15:45 is excluded. More than one qualifying strategy returns AMBIGUOUS_SELECTION without dispatch.

**AFBE-03.** Composition SHALL express trail 15 from actual fill and target actual short fill−7.5. The target amount is unavailable until real fill; a signal-price target/fabricated fill is prohibited. Unsupported fill-bound instructions SHALL produce `OC.PROTECTION_POLICY_UNSUPPORTED` or its versioned equivalent.

### 5.5 Shared pressure — STR-H2

Applies only to Morning Bull and the two afternoon policies. Producers SHALL calculate recent completed one-second measurements over (signal−30s,signal], baseline (signal−1830s,signal−30s] targeting 1800s with >=900s usable baseline, activity=recent volume/30/baseline volume-per-second, and wave-direction efficiency=signed price change/summed absolute movement. Preserve zero/invalid-denominator qualification rather than fabricated ratios.

Gap volume is volume after gaps >60s; qualification requires gap-volume share <=.05, finite measurements and recent observations. Failure severity is failed/resolved same-clock/direction waves from the exact five prior eligible-session roster. A failed resolved wave did not reach extension. Keep eligible zero-wave sessions; missing expected sessions are unavailable history, not a convenient shorter roster.

When qualified severity >=.5 AND activity >=1, reject continuation at efficiency <=.10 and fade at efficiency >=.50. Otherwise retain baseline under the pinned policy. Record any declared unqualified-pressure/insufficient-history/no-denominator fallback and its reason. A missing expected history session or arbitrary mandatory source fault MUST NOT be disguised as that fallback. H2 uses Bull/upward for Morning Bull/Bull Fade and Bear/downward for Bear Extension.

## 6. Five operator decisions, arbitration and live consumption

### 6.1 Operator outputs and dependency handling

| Operator | Own decision / permitted successful output | Required limits |
|---|---|---|
| Regime Discovery | Applicability, relevant RTH wave/DC and DC EMA classification; Eligible | Original time/calendar first; no session-owner Accepted prerequisite. Missing EMA matters only on a relevant path. |
| Market Condition | Captured market/feed/quote/current-cohort/calendar suitability; Eligible | No guard, pressure veto, strategy ATR cutoff or recapture of latest facts. |
| Trade Selection | Target economic rules, same-trigger group arbitration and one-shot result; Selected | No executable intent before final resolution and consumption. |
| Order Composition | Exact one-leg contract/order/protection/cost/capability binding; Composed | No selected intent means BlockedByUpstream, no placeholder order. |
| Risk Management | Target-specific quantity/funding/loss assessment and authority request; RiskApproved | No composed candidate means BlockedByUpstream, no reservation/broker call. Captured authority is not current spending authority. |

**DEC-01.** Every normal stage SHALL record its own result and explanation, including independent checks where useful and dependent `NotPerformed` checks with upstream result/reason. Do not repeatedly validate the same data across stages. Do not demand unrelated/later-path fields after a decisive non-applicable/waiting outcome.

**DEC-02.** Execution status SHALL be separate: control Pending/Running; terminal Evaluated, Failed, TimedOut, NotExecuted or Interrupted. Business decisions are stage-appropriate Eligible, NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, Selected, Composed, RiskApproved, BlockedByUpstream, or NoDecision for operational failure. NoTrade/Waiting are explained strategy aggregates, not generic substitutes for unavailable evidence.

**DEC-03.** Each result SHALL include operator/ordinal and evaluator version, snapshot/trigger/evaluation identity, previous-result IDs/hashes, performed checks with actual/required/missing values/units, rule/reason codes and plain-language explanation, started/finished/evaluated times/domains, event/stream links and recording identity Actor or Controller. Late/conflicting results MUST NOT overwrite canonical terminal evidence.

**DEC-04.** Preserve separate applicability, strategy state, input readiness, operational recording state and financial effect dimensions. Determine primary business explanation along applicability → wave/regime → market → entry/group → composition/risk. An 11:05 Morning Bull trigger with missing guard is NotApplicable with unused guard checks NotPerformed. Known no crossing is Waiting. Unknown required crossing context is InputUnavailable. If a necessary operator fails, do not infer its business decision. Submitted/Filled/Closed require actual financial receipts and remain visible even if later strategy recording fails.

**DEC-05.** Reason families SHALL cover outside-window/session, applicability unavailable, waiting for DC/crossing/extension, DC EMA unavailable or unsuitable, market unsuitable/unavailable, guard unavailable/excluded, pressure rejection/fallback, ATR unavailable/below10, extension/replacement reached, missed crossing/extension, consumed opportunity, unsupported configuration/protection, risk/funding rejection and upstream blocking. Use design §16.2/§18–20 codes (`MB`, `MBE`, `AFBF`, `AFBE`) with exact comparisons, not generic “accepted evidence” tooltips.

### 6.2 Same-trigger group coordination

**GRP-01.** Four target assessments SHALL share the technical GroupId. Trade Selection, not a sixth actor or controller economic rule, SHALL resolve the group using `RejectSimultaneous.v1`. Participation states are ExcludedKnownNotApplicable, ExcludedKnownDisabled, ExcludedKnownNoCandidate, EligibleCandidate, PotentialContenderUnknown. Decisive exclusion proof is sufficient; unrelated missing data cannot turn an excluded peer into a blocker. Unknown applicability/enabled status of a possible contender cannot be assumed excluded.

**GRP-02.** Zero candidates returns no selection; one candidate with no unresolved possible contender proposes a sole winner; >=2 candidates rejects all eligible candidates as `ES_DAILY.SIMULTANEOUS_CONFLICT`; a relevant unresolved contender gives `ES_DAILY.SELECTION_GROUP_UNAVAILABLE` at the live deadline. Noncontenders retain their own reasons. Context conflicts yield unavailable evidence under the same GroupId, never a new group. No implicit arrival-order priority.

**GRP-03.** Sequence SHALL be candidate assessment → bounded group resolution → short live per-wave compare-and-mark → final immutable Selection result. Do not hold the live single-writer section while waiting for peers, pipeline completion or financial I/O. Only the surviving sole winner with a free opportunity returns Selected. If already consumed, return OpportunityConsumed; do not promote another candidate or undo previous consumption.

**GRP-04.** Persist `SelectionCandidateAssessment` with target rules/checks, snapshot/upstream identities and applicability proof. Persist self-contained `SelectionGroupEvidence` with fixed roster, peer immutable assessments/exclusion summaries, unknown/eligible sets, proposed winner, actual consumption outcomes, final selected set, source-context/deadline evidence, schema and canonical hash. Hash excludes later assigned event IDs and PostgreSQL formatting. Each canonical Selection event SHALL embed the own-target snapshot and complete group evidence. Peer snapshots remain in their own events; do not claim missing peer data can be recovered from summaries.

### 6.3 Opportunity closure and restart behavior

**CON-01.** Known waiting/non-applicable paths do not consume just because evaluated. Trusted guard exclusion closes a Morning Bull wave; extension/replacement/window expiry ends applicable entry opportunities. Only the actual chosen first crossing/extension can select. Guard adjustment from .15 to .25 may keep waiting for a still-future .25 crossing.

**CON-02.** An actual entry crossing/extension rejected by pressure, ATR, group conflict/unavailability or required upstream evidence is missed/closed under its target rules. Selection followed by composition, risk, dispatch or recording failure SHALL NOT reopen it. If chosen fraction is unknown, do not guess it; future selection still cannot use an objectively earlier first crossing. Policy change/window change is not a new opportunity. A new genuine DC/wave can be.

**CON-03.** Consumption context known at capture stays in the snapshot; any later immutable predecessor/live compare-and-mark receipt SHALL be explicit decision input and persisted evidence, not mutation. Existing event-source rehydration may recover committed consumption without running decisions. Uncommitted state can be lost; no new durable financial duplicate guarantee is asserted.

### 6.4 Legal result combinations and aggregate derivation

**RESUL-01.** The following is the complete v1 execution/business compatibility table. A missing field is not `Eligible`. Check-level NotPerformed is not another execution/business outcome. Pending/Running are control events and MUST NOT occupy a canonical terminal result slot. Structurally illegal combinations are contract incidents, not successful or NoTrade results.

| Execution status | Permitted business decisions | Recording rule |
|---|---|---|
| Pending / Running | No terminal business decision; nullable control value only | Actual observed control evidence; no fabricated operator start at projection time. |
| Evaluated | Stage-success decision from the table below, or permitted negative/unavailable disposition | Actor-evaluated reporting path only; not Controller-invented success. |
| Failed / TimedOut / Interrupted | NoDecision | Actor or Controller with actual observed failure/cancellation evidence and category. |
| NotExecuted | NoDecision | Controller explicitly records that the actor did not execute; never a fabricated business rejection. |

| Operator | Sole positive business decision | Other permitted Evaluated dispositions |
|---|---|---|
| Regime Discovery | Eligible | NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable |
| Market Condition | Eligible | NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, BlockedByUpstream |
| Trade Selection | Selected | NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, BlockedByUpstream |
| Order Composition | Composed | NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, BlockedByUpstream |
| Risk Management | RiskApproved | NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, BlockedByUpstream |

**RESUL-02.** Each negative decision SHALL identify its owning rule and performed checks. NotApplicable requires positive time/session/disabled-target evidence, not absence of inputs. BlockedByUpstream SHALL reference actual prior result identity/reason; it cannot claim downstream independent checks failed. A missing configured value is ConfigurationUnavailable; missing/unusable source evidence is InputUnavailable. An actor can evaluate independent diagnostics without changing these dependency rules.

**RESUL-03.** Aggregate derivation SHALL use the first decisive evaluated result along the economic dependency path. Known NotApplicable yields NotApplicable; known not-yet-DC/crossing/extension reasons yield Waiting; known economic rejection/conflict/missed/consumed reasons yield NoTrade; required active-path source/configuration absence yields InputUnavailable/ConfigurationUnavailable. Five positive stage decisions yield RiskApproved, never Submitted. If no necessary evaluated result can establish the path, aggregate strategy state is Undetermined. Operational recording state is independently Complete, Partial, or Failed/Interrupted as supported by actual evidence. A later irrelevant failure does not erase an already proven business reason, but remains visible.

**RESUL-04.** Finalized means all five canonical terminal records exist; it does not mean all actors evaluated, all stages passed, all records reached the projection, or submission occurred. Include stage counts by execution status and a completeness/success distinction in the final event/query. Partial records SHALL NOT be finalized by a restart task. Financial Submitted/Filled/Closed/Unknown evidence and profile handoff disposition are separate dimensions and cannot be inferred from positive stage counts or absent receipts.

## 7. Configuration, preparation and current financial boundary

**CFG-01.** Resolve one logical versioned strategy bundle into four target projections. Retain publication/authority/effectivity and exact content hashes; eliminate runtime operator-specific economic parameter reads, not legitimate authoring/publication. Unknown policy/capability/configuration on an active path yields ConfigurationUnavailable, with no legacy/logistic/quarter-threshold/direction fallback.

**CFG-02.** Catalog SHALL distinguish wave regime from order bias: Morning Bull Up/Buy; Morning Bear Down/Sell; Bull Fade Up/Sell; Bear Extension Down/Sell. Exact variants SHALL separately permit ES/Futures, direction, scope and maximum quantity. Reuse `ts-direction-es-daily-v1` only if its unchanged qualified content supports this matrix; changed semantics require a new version. Actual builder/payload compatibility, not a mocked intent, is required.

**PRE-01.** A logical `EsDailyStrategyPreparationCoordinator` SHALL orchestrate existing owners on startup, calendar/session transition, source-session completion, forecast-month transition and authorized reference changes. It SHALL request historical summaries via existing history command acceptance/completion; guard via `CalculateEsDailyGuardCommand`/history actor; H2 via committed session summaries; indicators via source owners; and calendar/instrument/policy via authorized reference owners. It MUST NOT perform eligibility or invoke missed ITI workflows.

**PRE-02.** Publish target-specific Unprepared/Preparing/Ready/Unavailable immutable views. Preparation identity SHALL bind scope/root, lineage, target month/session, calculator/schema version and exact roster/fence. Reuse matching immutable content; no six-month rebuild per start/test or per-signal fitting. Capture required manifest kind, applicable interval, source maximum time, sample/count/roster, algorithm/quantile convention, publication/calculation receipt, identity/hash and availability.

**PRE-03.** Morning Bull needs monthly deterministic quantiles, Bull/upward H2 and indicator warmup. Morning Bear needs genuine indicator/market context, no quantile/H2 entry prerequisite. Bull Fade needs Bull/upward H2; Bear Extension needs Bear/downward H2, with declared fallback only. None requires learned model fitting, logistic artifacts or HMM. Fixed policy, warmup, quantile calibration and rolling statistics SHALL remain distinct preparation kinds.

**PRE-04.** Monthly guard uses [forecast month−6 calendar months, forecast month), complete expected/eligible roster and linear quantiles; require samples in each consulted feature distribution including downside subset. Do not invent a minimum-sample gate. H2 freezes prior-session evidence; no current-session outcomes. Preserve raw/bar/hybrid lineage. Late first Ready preparation may affect only new genuine triggers with the original authorized roster/month; old snapshots remain unchanged. Corrections after Ready are new revisions for a future qualified session by default, not repinning past/current assignment.

**PRE-05.** Separate authorized recipe/policy binding from prepared-data result publication where currently coupled. Preserve existing assignment/activation rules. A source/publication contract unable to express this separation is an explicit dependency, not permission to bypass authority or block reporting.

**FIN-01.** Preserve approved $25,000 underlying margin and $50,000 required capital per contract through the effective funding policy; enforce current one-contract maximum. Resolve actual per-target loss/risk settings, costs, available funding, positions/exposure and grants. Controlled historical 2% Morning Bull and 5% other-case settings SHALL NOT become universal live defaults. Inconsistent effective settings SHALL be reported.

**FIN-02.** The existing financial single actor SHALL admit/submit the actual candidate under current authority. RiskApproved alone is not Submitted. Actual fill anchors protection; expired authorization/window/flatten, passed target, unsupported distance or unavailable protection source SHALL receive the existing qualified protective disposition. Persist real order/fill/fee/position/cash/journal/reconciliation evidence. New general handoff/reservation/recovery protocols remain excluded under SCP-07; the explicit source/protection compatibility and existing financial-boundary obligations in BRG still apply.

## 8. Events and PostgreSQL read models

### 8.1 Event contracts

| Event | Required immutable content / meaning |
|---|---|
| `EsDailyStrategySignalDecisionRecorded` | EvaluationRequested control disposition, full target snapshot/schema/hash/original times, trigger/strategy and five-stage roster; not approval. |
| `EsDailyStrategyPipelineDecisionRecorded` | Full same target snapshot, actual operator result/prerequisites/checks/explanation, actor/controller and recording metadata. Selection includes full assessment/group/consumption evidence. |
| `EsDailyStrategyEvaluationFinalized` | Five actual terminal result references, aggregate dimensions/explanation and known financial links; not proof of submission. |
| `EsDailyStrategyEvaluationIncidentRecorded` | Available identities, failure category and payload/hash/diagnostic; not executable retry intent. |
| `EsDailyStrategySelectionGroupResolved` | Optional supporting event with finalized group evidence; not sixth stage or prerequisite for live result. |

**EVT-01.** Use existing append/delivery conventions; no new persistence gate/outbox or guaranteed append during outage. Operator events SHALL independently carry the original snapshot so a later committed operator result can establish a parent if the initial append failed. Never fabricate an initial event or recapture newer data. Canonical events are immutable/idempotent; conflicting content is an incident.

### 8.2 Logical table contracts

| Table | Required fields and keys |
|---|---|
| `trade.es_daily_strategy_signal_state` | PK EvaluationId; unique namespace/scope/trigger/strategy/horizon; SnapshotId/schema/hash and immutable `snapshot_data jsonb`; original trigger hash/publication, nullable contract/value-date/epoch/ordinal/session revision; exact event ns and original/receive/capture/cut times/domains; origin stream/event/revision and nullable initial link; five status/result links; applicability/strategy/readiness/recording dimensions; nullable group hash/participation/outcome/selected flags; known financial receipt links. |
| `trade.es_daily_strategy_operator_decision` | Canonical unique (EvaluationId,operator ordinal); DecisionId, operator/evaluator/schema, execution/business outcome, reason/explanation, `checks jsonb`, upstream IDs/hashes, actor/controller and timing/incident category, snapshot hash, originating event/stream revision; Selection candidate/group IDs/hashes and self-contained evidence or exact immutable group join. Supporting attempts MUST NOT count as extra canonical decisions. |
| `trade.es_daily_strategy_selection_group` | PK GroupId; unique (grouping version,namespace,scope,trigger); immutable schema/hash/`group_evidence jsonb`; nullable non-key business context; participation/eligible/proposed/final sets and consumption; source origin/checkpoint links. Missing peer events remain visibly missing. |

**PG-01.** Namespace/scope/trigger and contract/session/time filters SHALL support per-trigger audit; add indexes on those query paths and group/operator joins, subject to write/size qualification. Business metadata SHALL be nullable/status-bearing, never a prerequisite unique-key component. JSON preserves full typed status/provenance; exact ns and canonical hash evidence survive timestamp/JSON formatting.

**PG-02.** For each ordered committed source event, one ordinary projection transaction SHALL insert/verify immutable snapshot/group content, update relevant result/progress columns and advance that source checkpoint. Redelivery is idempotent by source event identity. Check stream revisions; fill delivery gaps from already committed events, not invented decisions. Different financial streams SHALL retain separate positions/checkpoints; one event ID does not order unrelated streams.

**PG-03.** Parent creation SHALL work from any committed snapshot-bearing event. Never rewrite snapshot/original trigger data; only progress/result/link columns change. Hash/content conflict raises an incident without overwriting. Query SHALL expose projection lag, incompleteness and missing origins rather than NoTrade. Projection failure does not erase authoritative committed evidence.

**PG-04.** Rebuild only from committed events into an isolated replacement projection; compare parent identities, canonical hashes, five-stage details, group content and aggregates before cutover. No strategy/financial commands may execute. No automatic purge at initial rollout. Any future retention/archive must preserve referenced immutable context, audit/financial links and demonstrated query/rebuild access. Quota/overload is an incident, not silent deletion or deferred executable work.

## 9. Failure, ordering and UI behavior

**OPS-01.** Normal controller invocation SHALL visit all five stages in order, including reporting paths. Finalization requires five terminal records. Where controller/storage remains available after an operator exception, timeout or cancellation, a truthful Controller-recorded failure/disposition and later reporting-only attempts are permitted. It MUST NOT claim actor-evaluated success. Process/storage failure may leave missing/Pending/Running records; do not create replacement decisions on restart.

**OPS-02.** Use bounded live work and existing expiry; abandon expired signals with diagnostics where possible. Operational queues MUST NOT become a durable recovery queue for market intent. Measure capture/stage resources and tail latency; this specification does not revive unmeasured 100ms stage budgets or a recovery-completion SLA. Preserve source-ordered measurement facts while workflows run independently of later financial latency.

**UI-01.** Workflow rows and tooltips SHALL show strategy, original signal time, snapshot/evaluation identity, five real stage decisions and precise reasons/checks, including waiting, inactive, unavailable and failed/incomplete distinctions. DateTime SHALL show a real applicable timestamp or explicit absence presentation, not a strategy label such as Unassigned. Green means that stage's named successful result, not that a broker trade was submitted. Submission/filled/closed require financial evidence.

**UI-02.** Append status-console messages with timestamps/run context rather than overwriting one line. Preserve Development captions and chart semantics. ES/VX charts and Market Outlook require independent supplied display observations when UI coverage is claimed; snapshot-only success does not prove those analytics. Query-time stale/incomplete diagnostics SHALL be labeled as such and not persisted as invented operator events. Do not conceal actual financial effects behind recording failure.

## 10. Research backtesting and legacy parity

**RES-01.** Before changing research execution, create a named immutable baseline manifest covering all available raw/bar files and transitive inputs, calendars/contracts/sessions, warmup/hybrid lineage, calibration/model inputs where actually used, original policies/configuration, executable/code versions, expected trade/monthly/annual outputs and verifier/export scripts. Record hashes, missing dependencies, resolution/period/strategy coverage and original execution/cost conventions. Preserve originals under their identity; no overwrite, implicit replacement/download or regenerated expected outcomes.

**RES-02.** The existing [partial inventory](backtesting-inventories/es-daily-legacy-research-reference-inventory-v1.json) is not a complete archive. Retained three-family runner/verifiers and prior aggregate match counts are not proof of redesigned five-operator or real-emulator parity. Morning Bear's twelve drawdown examples do not establish full historical coverage. Absent corpus scope SHALL remain NotQualifiedForScope.

**RES-03.** Keep named `LegacyResearchCompatibility` and `SnapshotWorkflowResearchComparison` routes. Old calculations remain a frozen independent reference. The new comparison SHALL construct causal snapshots independently of expected trades and run the shared C# five-stage decisions; research execution may use a separately pinned simulation adapter, never another hidden eligibility implementation. Preserve original nanosecond ordering, native clocks, initialization, first events, windows, preparation fences and shared-capacity semantics.

**RES-04.** Before comparison, map each required field to observed source, causal derivation, explicitly modeled input or explicit absence. Raw trades/second bars alone do not certify historical quotes/depth, feed health, economic-event coverage or financial authority. Do not invent Ready/Clear/Accepted flags to reproduce a reference. Missing facts remain operator inputs and separately limit comparison qualification. Models SHALL have named assumptions/version and be specified independently of desired results.

**RES-05.** Legacy-policy/model variants SHALL be labeled; they cannot establish unchanged current Development policy or observed-market parity for absent facts. Legitimate NoTrade under known inputs, unexplained mismatch and unavailable comparison evidence SHALL remain distinct. Preserve raw and bar results separately; source-resolution differences cannot be normalized away.

**RES-06.** Map legacy OfferId/other identities to the canonical economic opportunity key with auditable source evidence. Detect duplicates, ambiguous/missing identities and unmatched trades; do not choose a nearest timestamp or match using changed actual fill times. Do not force a match when detector/trigger semantics changed. Retain both native identities and the mapping.

**RES-07.** Compare source/trigger → snapshot fields → operator checks/results → selected opportunity → instructions → execution/fills → costs/accounting → aggregates/distributions. Each layer SHALL report ExactMatch, WithinPinnedNumericalTolerance, ExplainedDifference, UnexplainedMismatch or NotQualifiedForScope with precise field/rule/source evidence. Under identical input/semantics discrete IDs/source times/tick prices must match exactly. Only justified numerical quantities may use pinned tolerances. Explained differences are not exact-parity passes, and equal final P&L cannot erase changed decisions.

**RES-08.** Report strategy/mode/period coverage, first divergence, matched/missing/extra/ambiguous opportunities, gross/fees/slippage/net, monthly/annual and shared-capacity results, qualification scope and difference ledger. Necessary corrected defects/new trigger coverage/policy/execution differences require explicit review and a separately identified accepted baseline; retain the original. No arbitrary percentage target, widening tolerance or updating expected data to pass is permitted.

## 11. Snapshot-driven application backtesting

### 11.1 Profiles and case schema

| Profile | Actual execution / claim |
|---|---|
| SnapshotDecision | One four-target trigger group through actual five operators, normal events and PostgreSQL projection. Proves decisions for supplied inputs, not correctness of feed generation. |
| StatefulSnapshotSequence | Ordered groups, fresh run identity and immutable prior/consumption context; proves first-event, arbitration and one-shot sequencing. |
| ApplicationLifecycle | Shared opening workflow plus actual isolated financial actor/emulator, broker inputs, real fills, later observations and shared monitoring/exit path; proves healthy open/close financial lifecycle. |
| FeedIntegration | Historical/genuine/authored streams through source, indicators, detector, snapshot builder and same workflow; proves source-derived capture/coverage and boundary behavior. UI analytics require declared coverage. |

**APP-01.** Each immutable `EsDailySnapshotCase` SHALL contain schema/CaseId/content hash; profile; named source/model provenance; namespace/resource recipe; exact snapshots or causal source manifest; original identities/cuts and scenario clock mapping; pinned operator/configuration/preparation manifests; context/sequence ordering; independently derived expected checks/opportunities/orders/financial invariants; required events/projections/UI coverage; and bounded completion/cleanup criteria. Expected outcomes SHALL NOT populate input decisions or directly create expected financial rows.

**APP-02.** Reuse the existing controller/worker protocol and owned-resource safeguards for provisioning, access isolation, cancellation, retirement and interrupted-run inspection. Start each independent case with fresh trading/financial/consumption state and unique run namespace; repeated cases may reuse only immutable preparation keyed by full source/recipe identity. A runner restart may report/retire an interrupted run, not resume its live entry evaluation. Infrastructure operation idempotency is not strategy replay.

**APP-03.** The snapshot profile SHALL not require native market host, public/paid feeds, ES/VX subscription recovery, unrelated analytics, all six-month history or calendar downloads to invoke supplied snapshots. Register the same strategy entry/evaluators plus only the exercised persistence/financial services. This removes startup dependencies, not business checks or current financial authority. Preserve broader feed/full-application qualifications as separate profiles.

### 11.2 Shared C# qualification and access enforcement

**APP-04.** Retain Development and test qualification manifests for shared command/actor/evaluator types, assembly content hashes, binding/dependency graph, resolved policy/configuration hashes and explicitly allowed infrastructure differences. Same DLL with environment-selected economic branches is insufficient. A named legacy/model comparison is not production parity. The shared redesigned entry SHALL work in Development before its backtest qualifies implementation parity; preserve DR1 and qualify a new candidate/reference separately.

**APP-05.** Restricted dependency bindings and access auditing SHALL deny and record undeclared economic reads, including cache fallback. An attempted forbidden read fails qualification even if it returns fixture-equivalent content. Demonstrate missing-field cases cannot fetch replacements. Permit normal event/SQL publication and real financial authority through explicit role boundaries. Lifecycle monitoring/exit dependencies SHALL be inventoried and qualified, not assumed covered by entry-only checks.

### 11.3 Scenario clock and causal progression

| Owner/use | Clock contract |
|---|---|
| Applicability/source age/cohort/calendar | Original historical event evidence and causal scenario cut; unchanged original timestamps and source precision. Live uses truthful actual source/receive facts. |
| Entry/group semantic expiry and session flatten | Declared isolated scenario timeline via shared clock abstraction and recorded versioned mapping. Live physical expiry stays enabled. |
| Financial authority/grant/position owners | Their qualified clock contract mapped consistently to scenario semantics. Unsupported owner is a blocker, not permission to bypass/extend authority. |
| Broker fills / monitoring/protection | Causally supplied execution/observation timestamps in the same declared timeline; actual fill establishes position/protection state. |
| Operational watchdog/cancellation/I/O/shutdown | Monotonic physical elapsed time independent of frozen or accelerated scenario time. |

**CLK-01.** Persist original, scenario and physical processing times/domains/mapping separately; never rewrite history to appear current. Identical shared rule evaluation SHALL use the injected shared clock contract, not a backtest-only strategy branch. Every relevant owner/timer SHALL appear in the binding/clock inventory before lifecycle qualification.

**CLK-02.** Cases SHALL specify deterministic total ordering of equal-time events using original source sequence and declared source/timer priorities. Preserve actual original order; invented ordering cannot be reported as observed parity. Use named causal barriers with owner/event evidence, not arbitrary sleeps. At entry acceptance the runner SHALL release the declared next broker/quote events needed to produce a fill before waiting for position-established evidence. It SHALL then await actual fill/position/protection establishment before advancing to later dependent strategy/monitoring actions. A barrier MUST NOT wait for an effect whose required input it prevents from being released.

**CLK-03.** End-of-scenario handling SHALL drain only bounded outstanding declared effects and require actual terminal evidence. Missing fill/close/projection/barrier evidence gives Timeout/Incomplete, not a manufactured trade or success. Do not advance until a desired outcome appears or fabricate extra closing ticks. No scenario mechanism changes live no-replay behavior.

### 11.4 Full lifecycle and financial oracle

**LIF-01.** Opening snapshots SHALL contain no future price, fill, extension, realized P&L or peak. Supply an independent scenario sequence of bid/ask/depth, market times, broker latency/fill/fees/slippage assumptions, later source/qualified native-extension facts, clock/flatten events and actual-fill-bound position/protection observations. Run the existing shared monitoring/exit interfaces; fixtures MUST NOT directly dictate a strategy exit reason or write a desired closing fill as an application result.

**LIF-02.** For every profit/loss case, retain actual chain: four snapshots → five decisions each → sole selected opportunity → composed and risk-approved candidate → existing single-actor admission/submission → opening order/fill/position/protection → authentic later exit condition → closing order/fill → flat position, fees, cash/journal and reconciliation. Assert exact policy, contract, side/quantity, evidence links, ordering and absence of extra orders/fills/unintended positions. Compare P&L independently using actual fills, multiplier, quantity and declared costs without double-counting slippage.

**LIF-03.** Verify financial durability by reading committed financial evidence and using existing qualified reload/rehydration checks without rerunning strategy decisions or submitting again. Financial receipts/revisions SHALL agree across authority/emulator/ledger, open and close effects, final position and accounting. If no applicable reload qualification exists, mark durability scope unqualified rather than inventing recovery behavior. Strategy reporting gaps do not establish financial absence.

**LIF-04.** Required healthy matrix: Morning Bull profit and loss; Morning Bear profit and loss; Afternoon Bull Fade profit and loss; Afternoon Bear Extension profit and loss. Each independent case SHALL reuse eligible preparation, start with fresh mutable state and satisfy the same financial checks. Afternoon coverage SHALL additionally exercise qualified full H2 history, not only fallback. Additional normal-waiting/NoTrade/missing-data cases SHALL not be substituted for these eight actual lifecycles.

**APP-06.** Namespace, PostgreSQL/NATS resources, broker route and credentials SHALL be isolated from Development/production. No live-account authorization or secrets in snapshots/artifacts. Retain normal provisioning/retirement/access auditing and ensure test reset/cleanup cannot affect DR1, other runs or Development databases. Report resource leaks/cleanup failures separately from business results.

### 11.5 Profile effect permissions and submission boundary

**EFF-01.** Every run manifest SHALL specify an immutable infrastructure `EffectPolicy`, validated by the isolated controller before invocation. It defines allowed external effects, not economic eligibility. The same shared operators SHALL calculate the same decisions from the same policy/input/context. No actor may branch into a more permissive strategy because of this effect policy. This technical execution boundary does not filter live snapshot creation or dispatch.

| Profile | Permitted effects | Forbidden effects / terminal proof |
|---|---|---|
| SnapshotDecision | Normal strategy events/projections, isolated reporting, actual shared decisions, recording a prepared financial handoff request in a nonexecuting collector | No executable broker submission, financial reservation/admission/commit, order/fill/cash/position mutation or financial-recovery work created by that request. Terminal proof is decisions plus `NotDispatchedByProfile`, not a financial receipt. |
| StatefulSnapshotSequence | Same as SnapshotDecision plus owned in-process strategy group/consumption state and its ordinary strategy audit events | No financial effects. Reused strategy context is explicit; independent sequences still start fresh. |
| ApplicationLifecycle | Actual isolated existing financial authority/admission, emulator orders/fills/protection/close/accounting/reconciliation, ordinary financial recovery only where already supported and explicitly in test scope | No Development/production routes or accounts. Only actual owner receipts prove financial effects. New resilience is not implicitly qualified. |
| FeedIntegration | Source/indicator/detector/builder and strategy reporting effects by default; declared UI observations/analytics | No broker/financial mutation by default. A financial integration variant must explicitly opt into the ApplicationLifecycle effect permissions and isolation gates. |
| SnapshotWorkflowResearchComparison | Shared decisions, strategy audit/results and separately declared research simulation outputs | No application financial submission by default; simulated fills/P&L are labeled research outputs, not actual owner receipts. LegacyResearchCompatibility remains its separately pinned offline route. |

**EFF-02.** After Risk Management has genuinely computed its decision and prepared the normal handoff request, the shared external dispatch boundary SHALL enforce the declared effect policy. Decision profiles bind a nonexecuting collector which records the exact request identity/hash and `NotDispatchedByProfile`; it MUST NOT return a broker acceptance, financial grant/reservation, submission receipt or fake durable order. This is an explicitly allowed infrastructure binding difference under APP-04, not a substitute evaluator or preapproved stage result. Required financial facts remain actual supplied observations, and unknown authority is not fabricated as valid.

**EFF-03.** If current Risk Management couples its business decision to irreversible financial work before any enforceable handoff boundary, expose that as a compatibility dependency and extract/qualify the shared boundary before accepting decision-only cases. Do not toggle off economic checks, inject RiskApproved or claim full five-stage success when the actual risk result cannot be produced. ApplicationLifecycle uses the same decision and handoff path with the real isolated adapter.

**EFF-04.** Nonexecuting profiles SHALL have no executable broker credentials/route binding and no financial write capability. Audit attempted effects: any prohibited dispatch/reservation/order/fill/accounting mutation is a qualification failure even if rejected downstream. Verify independently that no financial operation was created and no financial balances/positions changed. Audit event/projection writes remain permitted. A missing/unknown effect policy or invalid profile combination fails closed at the isolated invocation boundary with a technical incident, never an invented business NoTrade.

**EFF-05.** Existing financial recovery is enabled only within its actual owner/scope per REC-01/02, not triggered by a collected decision-only request. Inspect interrupted lifecycle financial work before retirement; preserve unresolved evidence/resources under existing ownership safeguards. A case cannot gain submission permission by changing profile metadata after start.

## 12. Metrics, skewness and performance

**MET-01.** Report per-target trade net P&L and daily marked P&L/returns separately, with units, dates, data mode/lineage, quantity/risk normalization, sample count, marking and cost conventions. Preserve legacy estimators for legacy-parity aggregates. A new diagnostic estimator SHALL be labeled separately, not rewrite reference results. Do not insert zero-P&L trades for no-trade days.

**MET-02.** For new descriptive diagnostics, use adjusted sample skewness only for n>=3 and nonzero variance; otherwise NotEstimable. Report the estimator, sample count and limited-sample caveat; eight authored happy cases cannot establish empirical skew. New tail diagnostics SHALL state lower-tail 5% empirical quantile and mean of observations at/below that quantile, with realized sample/tie counts and units; report these as losses with an explicit sign convention. Preserve different legacy formulas as separate measures. Report gross/net, fees, win rate/mean/median win-loss, worst trades, equity drawdown, adverse/favorable excursions, giveback, protection overrun and exit reasons where evidence supports them.

**MET-03.** Preserve strategy-specific skew explanations as mechanisms, not forecasts or sizing changes: Morning Bull full-T trail versus variable remaining native-extension reward; Morning Bear extension reward versus actual-fill cash high-water drawdown and opening costs; Bull Fade reversal profit versus continued-up-wave/gap exposure; Bear Extension fill-bound 7.5 target versus 15 trail and rebound/gap exposure. Side alone determines neither skew sign nor maximum loss. Separate early/late Bear Extension windows and shared-capacity portfolio results from independent strategy sums. Future realized skew SHALL not enter earlier decision snapshots.

**PER-01.** Benchmark preparation cache lookup, fresh resource/state setup, capture, each operator, group wait/consumption, SQL/event projection, emulator/fill/monitoring, reconciliation, UI publication and shutdown. Retain counts/bytes for queries/transactions/messages, preparation hits/misses/calculations, snapshot retention and idle waits, plus latency distributions. No repeated history preparation or physical pacing is required merely to test supplied snapshots. No runtime improvement or fixed SLA is claimed before measurement; performance changes SHALL preserve persistence and financial correctness.

## 13. Qualification matrix and completion gates

All rows are **Pending** at publication. They describe later isolated qualification, not authorization to start services or run tests now. Each evidence bundle SHALL record CaseId/run/profile, input/expected/actual hashes, code/bindings/policies, resources/clock mapping, actual events/results and verdict with precise unsupported scope.

| Gate | Required fixtures/evidence | Requirements |
|---|---|---|
| Q01 Capture and schema | Four snapshots per healthy trigger including disabled/out-of-window/missing financial/data cases; exact precision/hash/type/version vectors, original float fidelity, no mutable aliases; nonfinite diagnostic encoding; absence versus zero/NotObserved; delayed context never samples latest | SCP, ID, DAT, NUM, WIRE |
| Q02 Trigger/source | Real completion mapping, both clocks/early crossings/extensions, epoch/ordinal consistency, duplicate/late/recovery/conflicting delivery, first-event publication coverage and gaps | SRC, TIM |
| Q03 Five decisions/UI | Twenty healthy records with legal execution/business tuples and exact reasons, actor/controller identity; outside-window missing guard, waiting versus unknown, unused checks NotPerformed; aggregate/finalized truth tables and no false Submitted; appended console and declared chart/Outlook coverage | DEC, RESUL, OPS, UI |
| Q04 Morning Bull | Guard AND/equality boundaries, .15/.25 choice/downside adjustment, first crossings, DC/replacement/extension priority, jumps and no interpolation; current versus historical EMA cohort; pressure reject then improve; required missing guard | STR-MB, STR-H2 |
| Q05 Morning Bear | ATR below/equal/above10 at original crossing; missing ATR; no H2 dependency/veto; DC/extension jump priority; actual-fill cost/high-water drawdown and native exit | STR-MBE |
| Q06 Afternoon policies | Up-wave short binding, midpoint off-tick translation, passed geometry; correct clock/direction H2; efficiency .10/.50 and activity/severity boundaries; actual-fill target; 13:30/15:00/15:45 and no wave/window reset | STR-AFBF, STR-AFBE, STR-H2 |
| Q07 Group/consumption | Excluded peer with unrelated missing data; unknown potential contender; simultaneous conflict without provisional Selected; missing/conflicting context keeps GroupId; concurrent same-wave groups allow only successful compare-and-mark; later pipeline failure/config change cannot reopen | GRP, CON |
| Q08 Preparation/configuration | Startup mid-session, month/contract roll, exact roster/zero-wave/missing session, late Ready, correction/new version, no current-session leakage; cache reuse; actual catalog capabilities and risk-policy inventory | PRE, CFG, FIN |
| Q09 Event/SQL integrity | Initial append absent but operator persists; canonical group supplies missing supporting event; duplicates/conflicts/reordered projection; separate stream checkpoints; partial peer visibility; isolated rebuild with no evaluator/broker calls; retention/payload/index load | EVT, PG |
| Q10 Best effort failures | Throw/timeout/cancel/overload/storage/process failure; truthful partial/Controller records, no fabricated NoTrade/finalization; new live triggers after restart but no old evaluation/intent replay; existing financial recovery remains separately enabled without strategy reevaluation | SCP, REC, OPS, DEC |
| Q11 Same C# / snapshot access | Development/new candidate versus profile manifests; no environment-selected strategy changes; deny/audit forbidden reads including missing-field cache fallback; effect allowlists/nonexecuting handoff and no financial mutation in decision profiles | RUN, APP-04, APP-05, EFF |
| Q12 Research | Complete legacy manifest/coverage and Morning Bear scope, source-to-field mapping, modeled provenance, canonical matching/duplicates/ambiguity, first-divergence layered verdicts, independent expected outcomes and untouched legacy originals | RES, MET |
| Q13 Scenario sequence | Owner-clock inventory, expiry/cohort boundaries, equal-time order, fill-input barrier without circular wait, no future leakage, finite physical watchdog, unsupported financial clock blocker, bounded end drain | CLK, LIF-01 |
| Q14 Eight lifecycles | All eight profitable/loss opens/closes through actual single actor, real fills/protection/monitoring/ledger/reconciliation and durability evidence; repeat fresh state/reused preparation; full afternoon H2 | LIF, FIN |
| Q15 Harness/integration | Run/resource isolation/access auditing, cancellation/interrupted-run inspection and safe cleanup; independent feed-builder/detector/indicator/UI coverage; profile claims reconcile with older harness work | APP, SRC, UI |
| Q16 Performance / compatibility | Measured hot-path/archive/SQL/message/retention costs and justified budgets; deterministic contract vectors; no measured improvement claimed without evidence; language-neutral C# reference fixtures for later Rust scope | DAT, PER, MET |

**ACC-01.** Specification review acceptance means requirements/traceability are agreed, not that gates passed. Qualification SHALL follow the explicit profile/component matrix in §13.1, not blanket Q01–Q11 prerequisites. Supplied-snapshot decision qualification is independent of genuine feed publication, preparation generation and full UI analytics qualification. Research, source-integration and financial lifecycle claims require their separate evidence. Document exclusions, reused component evidence and remaining blockers in every release claim.

**ACC-02.** Candidate rollout SHALL preserve DR1 and original evidence, identify exact shared C# source/package/configuration sets, qualify the new reference and retain rollback artifacts. Required schema/consumer compatibility and publication changes SHALL be reviewed before rollout. Unsupported capability, missing original corpus or forbidden access prevents the corresponding claim; do not loosen policy to obtain approval.

### 13.1 Profile-specific gate dependencies and evidence reuse

The following slices make gate scope explicit; they do not weaken any requirement. `Q02.delivery` covers trigger/identity/duplicate/recovery-routing behavior for supplied invocations; `Q02.source` covers real publication/detector coverage and source cuts. `Q03.core` covers five decisions/aggregation/query truth; `Q03.ui` covers actual console/charts/Outlook. `Q08.contract` covers resolved policy/manifests/roster and absence handling; `Q08.prepare` covers actual preparation owners/generation/publication. `Q10.strategy` covers strategy failure/no replay; `Q10.financial` covers preservation of existing financial recovery boundaries, without claiming a new resilience protocol. `Q15.isolation` covers run ownership/access/cancel/retirement; `Q15.feed` covers the actual source-builder integration. Other gates apply to the explicitly tested contracts/strategies.

| Claim/profile | Mandatory evidence | Separately required only for additional claim |
|---|---|---|
| SnapshotDecision | Q01, Q02.delivery, Q03.core, Q04–Q06 for the declared target rules, Q07 group/one-shot contract, Q08.contract, Q09, Q10.strategy, Q11 including EFF, Q13 decision-time subset, Q15.isolation and Q16 measured decision scope | Q02.source/Q15.feed, Q08.prepare, Q03.ui, Q12 and Q14 are not prerequisites for this limited claim. |
| StatefulSnapshotSequence | SnapshotDecision dependencies plus multi-group Q07/CON, sequence cancellation/duplicate cases and full declared Q13 sequence ordering | Genuine feed/preparation generation, UI, research and financial lifecycle still require their own evidence. |
| ApplicationLifecycle | StatefulSnapshotSequence dependencies plus Q14, applicable FIN/catalog/protection Q08, Q10.financial, financial/monitoring Q13, financial Q09 durability/receipt links and financial Q15.isolation | Full live source generation/UI/research parity not implied; any claimed subset must be separately qualified. |
| FeedIntegration | Actual Q02.source/Q15.feed plus relevant capture/decision/source failure Q01–Q11 slices, Q08.prepare for generated preparation, Q13 source ordering and Q16 feed costs | Financial effects require lifecycle permissions and lifecycle gates. Charts/Outlook claims require Q03.ui with their independent inputs. |
| SnapshotWorkflowResearchComparison | Applicable decision/sequence dependencies plus Q12, original-source/causal-adapter evidence for claimed periods and Q16 research scope | Full application financial lifecycle or observed-feed parity not implied by a research simulation. |
| Development rollout / production-policy parity | Shared C# decision evidence plus actual source coverage/integration, relevant preparation ownership, effective configuration/catalog, migration/consumer compatibility, financial boundary and rollback evidence under ACC-02 | Historical research exact parity and new resilience guarantees remain distinct claims. Any intentionally excluded rollout scope must be explicit. |

**ACC-03.** Each gate/slice SHALL be recorded as Pass, Fail, Pending or NotApplicableToClaim. NotApplicableToClaim is allowed only for an excluded slice listed in the matrix with an explicit reason; it MUST NOT waive a mandatory dependency. Missing evidence is Pending/unqualified, not Pass. Research comparison verdicts under RES-07 remain a separate layer; ExplainedDifference is not ExactMatch and cannot override a failed technical gate. Partial per-target acceptance is labeled with exact targets, never as complete four-strategy acceptance.

**ACC-04.** Reuse prior component evidence only when code/binding/policy/schema/encoding/source manifests and tested scope still match or a reviewed compatibility argument identifies the unchanged portion. Record original evidence identity, qualification date/run, dependencies and invalidation conditions; do not rerun a full feed bootstrap merely to accept an independently supplied snapshot. Conversely, matching assemblies cannot substitute for source-coverage evidence absent from the original qualification. Blockers remain attached to the claims they prevent.

## 14. Compatibility dependencies and deferred work

| Dependency | Required disposition before affected implementation/qualification |
|---|---|
| Genuine trigger coverage | Inventory current completion events and checkpoint linkage; raise a source-contract change if early crossings are not emitted. No silent new triggering semantics. |
| Existing session/preparation eligibility gates | Refactor into shared snapshot/reporting and independent preparation ownership; preserve authority while eliminating upstream business admission. |
| Catalog/protection representations | Qualify actual Up/Sell Bull Fade binding, raw/executable midpoint, native-extension exits, cash high-water and actual-fill targets. Unsupported forms stay explicit blockers. |
| Publication recipe versus prepared artifact | Separate immutable authorized policy from late original preparation result without replacing session assignment. |
| Financial/monitoring clocks and observation adapters | Inventory supported clocks and causal input barriers; unsupported owners block lifecycle scope rather than receive bypasses. |
| Decision versus financial effect boundary | Qualify the shared post-decision handoff seam, nonexecuting collector, effect-policy bindings and financial access restrictions before accepting decision-only cases. Existing coupled risk/submission code is a dependency, not permission for test-only approvals. |
| Numeric and persisted contract adapters | Preserve existing float/decimal semantics, opaque derived IDs and exact typed encoding; qualify supported schema versions/upcasts and actual event/PostgreSQL/API compatibility before accepting dependent code. |
| Legacy source archive and Morning Bear corpus | Complete inventory/preservation and scope matrix before parity claims; missing data remains known qualification limits. |
| Existing broader backtesting documents | Reconcile the [design](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md), [specification](Application-Backtesting-Data-Driven-Development-Parity-Specification-v1.md) and [plan](Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md) with named profiles. Preserve completed infrastructure/source evidence and unfinished qualifications; do not mark previous full-application work complete from lightweight results. |

Deferred: new portfolio risk-manager financial/exit resilience design; future ML calibration research; Rust port with separate C# parity qualification; retention-policy changes beyond initial no-purge; multi-contract policy changes. The existing Harness Case Editor TODO remains future harness work, not permission to add UI/code in this documentation task. Case editing must ultimately produce the same immutable versioned case contracts rather than alternate strategy rules.

## 15. Design-to-specification traceability

| Design revision 1.2 sections | Specification coverage |
|---|---|
| §1–2 objective/current split | §1–3 unconditional capture, ownership, same C# entry |
| §3.1–3.5 exact policies/funding | §4–7 target rules, H2, authority |
| §3.6 minimal Morning Bull pipeline | §4–6 typed inputs, contextual ownership, five decisions |
| §4–5 snapshot/capture/trigger/time | §3–4 identities, field statuses, immutable cuts, clocks; ID-02, NUM and WIRE concrete contracts |
| §6–7 operator/configuration access | §2, §6–7, §11.2 bindings and allowed reads |
| §8 financial boundary | SCP-06/07, FIN, LIF and explicit deferred work |
| §9–11 simplification/acceptance/open qualifications | §13–14 gates and compatibility dependencies |
| §12–13 events/PostgreSQL | §3–4, §8 full event and projection contracts |
| §14–15 best effort/no replay | SCP, REC, CON, OPS, RESUL and scoped Q10 |
| §16 Morning Bull/template/training/skew | §4–7, §12 and Q04/Q08 |
| §17–20 other targets/shared outline | §5–7, §12 and Q05/Q06 |
| §21 integration | §6 group/one-shot, §13 qualifications |
| §22 training inventory | PRE and RES; no learned-model runtime dependency |
| §23 group evidence/catalog/preparation/sequence | ID, GRP, CON, CFG, PRE, EVT, PG |
| §24–25 ML/skew measurement | §1, §12, §14 |
| §26 legacy research and revision 1.2 clarifications | §3 research key, §10 and Q12 |
| §27 snapshot-driven application and revision 1.2 clarifications | §11–13 shared implementation, EFF boundaries, isolation, clocks, eight lifecycles and profile-specific qualification |
| §28–29 C# first/references | ACC-02, §14; controlling design retains source links |

## 16. Revision 1.1 review-gap closure

| Reviewed gap | Normative resolution | Required later evidence |
|---|---|---|
| Numeric serialization could change existing decisions | DAT-03/04, NUM-01–04 and WIRE-01 preserve original numeric types/bits, decimal/tick meaning and baseline comparisons | Round trips and below/equal/above boundary vectors; unchanged decisions and explained research numeric differences |
| No-replay wording could disable financial recovery | SCP-04 and REC-01/02 distinguish strategy reconstruction from existing durable financial-owner work | Q10 strategy does not dispatch old evaluations; existing financial recovery remains enabled under original identities/contracts |
| Decision-only tests could submit real orders | EFF-01–05 define immutable profile permissions, post-decision nonexecuting handoff and forbidden-effect auditing | Collector identity/no fake receipt, no financial mutation, actual isolated lifecycle adapter and safe interrupted cleanup |
| Blanket gate dependencies contradict independent snapshot tests | ACC-01/03/04 and §13.1 give mandatory profile/slice dependencies and evidence reuse/invalidation | Each claim names Pass/Fail/Pending/NotApplicableToClaim gates; no skipped mandatory evidence or overstated source/lifecycle parity |
| Persisted identities, schema compatibility and result tuples incomplete | ID-02, WIRE-01–03 and RESUL-01–04 define canonical encoding/identity, version behavior, result/aggregate truth tables and migration limits | Reviewed full contract fixtures, actual adapter compatibility, illegal-tuple rejection, immutable projection rebuild and truthful finalization |

All five gaps have specification dispositions. Their code, contract artifacts, migration and qualification evidence remain pending. The design remains revision 1.2; its principles are unchanged. No implementation plan, implementation, migration, reference export, training, deployment or test execution is performed by this specification.


## 17. In-memory source and financial bridge — revision 1.4

The [bridge design](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) supplies the detailed contracts and failure semantics. Names are proposed until the implementation contract freeze; no existing journal receipt may be relabelled to close these requirements.

**BRG-01 — Prepared RAM and live source ownership.** Standard resident backtesting SHALL use the actual selected host-owned prepared RAM producer directly, with immutable reused history/configuration and fresh Run/financial state. A mandatory native child, original-source actor command/journal or second data qualification graph per Run/row MUST NOT be introduced. Live uses its actual feed/cache owner. Source kind, scope/epoch, instrument/session, coordinate domain, source revision/sequence, original times, declared coverage and health SHALL be explicit. PreparedHistorical MUST NOT claim LiveNative or a native/SQL receipt; SyntheticControlled remains labelled.

**BRG-02 — Observation hot path.** Ordinary source advancement, snapshot capture and pure strategy/monitor calculations SHALL perform no JSON/MessagePack encoding, content hashing/canonicalization, repeated history traversal, SQL/filesystem proof I/O or extra per-row sidecar proof RPC. Cold data preparation/load validation, actual feed transport, explicit reporting encoding and required material financial commits are separately scoped/measured. Remove indirect producer/consumer work too: fact-intake/monitor hashes, actor source writes/readbacks and unconditional per-price broker/financial reconciliation calls. Current financial state is read from its actual cache and refreshed by actual financial changes/owned recovery work, not SQL on every price row.

**BRG-03 — Immutable coherent data.** Snapshot creation remains unconditional and all five operator records retain their actual decisions/explanations. Source/protection absence MUST NOT be a pre-evaluation eligibility gate. Wave and comparable observation ordinals SHALL share their actual producer domain; original prepared/raw and optional native coordinates remain separately typed. Never rebase only envelope fields. Preserve raw nanoseconds with explicit bounded logical clock mapping; no future-row admission. Captured metadata/views/history are immutable or pinned until their consumers release them. Cold audit, financial evidence, UI and Save materialize the same captured content without rereading newer state; any required canonical hash is created at that cold boundary, not in capture.

**BRG-04 — Different acknowledgement meanings.** Source ACK/advance confirms actual required input consumption/ownership and is not a journal, financial transfer, broker acceptance or fill receipt. NoTrade market progress SHALL NOT wait for a source DB row. When a material condition occurs, retain the triggering data/obligation until the required durable financial ownership transfer. Do not await a future fill or broker task requiring later prices/virtual time on the sole source pump. AcceptedForSubmission/Pending/Unknown remain distinct from actual Submitted/Filled/Closed.

**BRG-05 — Mandatory financial persistence.** Before an external entry, close or protection/order amendment becomes ambiguous, the existing normal financial owner SHALL durably own its stable operation identity, account/position/owner fencing, required snapshot/actual decisions/source anchor, policy and risk/protection facts. Existing authority, expiry, capacity, netting, quote, duplicate and accounting checks remain. Required persistence failure cannot be called Submitted; a broker timeout cannot be called Rejected/Flat. No second competing financial protocol, direct ledger edit or fabricated committed anchor is permitted.

**BRG-06 — Audit separation.** Ordinary strategy audit/PG projection SHALL be bounded asynchronous best effort and cannot be an executable strategy recovery queue. Audit failure is RecordingFailure, not business NoTrade. Mandatory financial evidence SHALL be embedded/committed with the material operation or confirmed through its targeted committed prerequisites before dispatch. Neither a global audit drain nor unrelated NoTrade backlog may be a source/exit/handoff prerequisite. Legacy pre-handoff checks remain in the legacy profile until the explicitly versioned successor evidence is qualified; removing a bool is not equivalence.

**BRG-07 — Independent ordered exits.** The actual position owner SHALL incrementally apply the unchanged exit/stop functions to every required ordered price/extreme update and cutoff timer independently of ITI, strategy horizon/queue, UI, audit and Save. Do not use a last-value cache/unordered extrema as a lossless stop path. Owner identity/contract is the held position's, not a new current-front selection. Preserve the existing same-time quote/fill/stop order and normal matching/costs; later data must not erase an already detected close condition.

**BRG-08 — Durable exit latch and failure window.** A detected exit SHALL be latched under one normal close identity and transferred durably; rebound, duplicate callbacks or UI Stop cannot erase it. Detection in RAM alone is not crash-safe. The before-append window SHALL have an explicit qualified source retention/reconstruction or actual broker protection mechanism. After append/dispatch/unknown reply, reconcile the original operation under existing idempotency rules before any retry; never infer exactly-once delivery or submit a new strategy entry. Accepted/pending closes and filled-but-unposted closes remain owned and recoverable.

**BRG-09 — Recoverable protection state.** Declare the actual durable entry/fill/locked threshold/policy, activation/effective protective state, pending close identity and trusted source cut needed by the selected recovery mechanism. Do not label every volatile extreme ratchet a synchronous financial checkpoint. Broker-held protection, bounded/coalesced checkpoints and qualified financial-only reconstruction require explicit semantics; an older looser stop/current quote is not exact recovery. Unknown protection stays fenced/retained with its selected normal safety response. No universal outage guarantee or general risk-manager implementation is added; missing minimum coverage blocks activation.

**BRG-10 — Bounds, gaps and Stop.** Use direct single-owner calls or explicitly bounded ordered buffers; never silently drop/coalesce exit observations. Replay gaps/overflow/EOF stop the affected advancement and new entries, retain financial state and report the real fault. Live faults preserve the material owner and any actually installed protection and invoke the specified existing safety/recovery policy; no invented quote/fill/flat result. UI cancellation stops strategy admission only; required source/quote/clock/exit and financial tasks continue. Release/Discard/next financial Run require actual flat/no pending orders plus financial drain/reconciliation/join, or retain the scope and evidence.

**BRG-11 — Financial recovery, not strategy replay.** Recovery SHALL use actual financial operation/position/broker state and the versioned durable anchor/protection state. Bounded reconstruction of an owned exit tracker from declared immutable backtest data, if qualified, is not permission to rerun entry operators, re-submit fills, fabricate historical executions or feed past prices as current live quotes. An unknown source cut cannot be normalized into continuity. Missed pre-handoff entry opportunities remain missed.

**BRG-12 — Explicit compatibility.** Producer, protection admission, entry/fill monitor initialization, source catch-up, monitor deduplication and recovery readers SHALL all understand the new source/anchor semantics. Preserve old journal-backed readers for old data and reject unsupported versions. Do not manufacture FramesObserved IDs/revisions, claim sparse anchors are a complete native journal, or silently fall back to a legacy route. Default execution remains off. Rollback preserves financial truth and requires compatible retained recovery or actual flat/joined ownership.

**BRG-13 — Focused evidence and performance.** Prove source SQL/proof/serialization/hash counts are zero across different ordinary observation counts, including an open position with many nonmaterial updates. Distinguish financial setup/actual effect SQL, event-driven reconciliation and actual-trigger audit from source work; renaming per-row writes does not pass. Verify raw stop touches without ITIs, extension ordering, delayed fills, cutoff, gaps/overflow, audit saturation, cancellation and the BRG-08/09 crash windows. Morning Bull profit is first, followed by loss, No Trade/repeat, then all eight cases on one exact successor. Preserve existing 120-second controlled ceilings and memory scopes; freeze measured actual-path budgets before full-session qualification. Earlier nonfinancial timing and old eight-case functional evidence SHALL NOT be relabelled as new financial performance or resilience passes.

**BRG-14 — Scope and authority.** Use the same four strategy/risk/exit/single-actor/emulator rules and the current selected code/policy/input versions; no new defaults, retuning, source quote inference or broad recovery framework. The owned-source/protection adapters and evidence schema change, and require qualification. Preserve DR1/SB1/V33/original V8, accepted TFV8 references, research, original failures, current databases/broker data. This documentation revision runs no build/test/services, creates no financial state and releases no Development, financial execution, commit/push or activation.


**BRG-15 — Bounded late-fill protection catch-up (revision 1.5).**

[Bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) section 11.2.1 and [implementation plan 2.6](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md) govern the narrow late-fill contract and focused tests. Observation coverage SHALL be established before the first possible unreported execution. Initialize at the actual execution/source cut, not callback/commission-arrival time or the latest price. PreparedHistorical uses immutable source indices; LiveNative requires bounded retention or a qualified equivalent incremental tracker. Catch-up meets ongoing monitoring exactly once, without gaps, duplicate application or future-data exposure. Preserve current fill/fee facts and stop/matching/cost semantics.

Required source/exit progression does not wait for a future fill or commission. A stop discovered during catch-up remains latched to the same durable financial close, using normal actual executable inputs, never an invented historical fill. Missing/ambiguous cuts, coverage gaps or overflow retain financial ownership/protection, fence new entries and report the fault. UI Stop/Save cannot discard financially owned observations. This is financial-monitor catch-up, not entry-strategy replay; no per-tick SQL, encoding or hashing is introduced.

Qualification covers delayed fill and commission notification after an extension/stop touch, equivalent protection state at the same cut, once-only boundary/duplicate handling, insufficient retention/unknown cuts, cancellation and zero ordinary-source SQL. Delayed reporting does not justify claiming identical realized fills/PnL. Existing IN01/IN05 gates and 120-second case/memory limits apply; no package or broader recovery framework is added.

[Exact prior revision 1.4](ES-Daily-Strategy-Data-Snapshot-Specification-revision-1.4-archive.md) is preserved. Documentation only: no code/configuration/schema changes, builds, tests, services or financial execution. Development remains stopped; preserve DR1/SB1/V33/original V8 and current data. Integration qualification remains 1/8 (12.5%), IN00 build readiness only.
