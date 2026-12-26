# IM04 — verified prepared-source compatibility blocker

IM00–IM03 are accepted: **4/9 (44%)**. IM04 profit is not accepted; IM05–IM08 remain gated. SP16–SP19 remain unaccepted. Development/live brokers remain excluded; DR1/SB1/V33 and research results are preserved.

## Actual bounded result

Corrected V6 uses V33's accepted-trade journal sources, genuine parent progress, controller-state caching and scalar receipt access. Its 120-second profile reserves 45 seconds for cleanup. It failed with `SUPERVISION.OVERALL_TIMEOUT_CLEANUP_RESERVED` in FixturePreparation at **75.0251245 seconds**. The last published authenticated checkpoint was **raw ordinal/native ACK 894**, historical 08:53 New York. The financial adapter requires the existing **1,407-row prefix** before funding/configuration and entry admission. No strategy entry or order submission was reached.

Run root: `D:\IFM\Backtesting\B3-Control\financial-lifecycle-5820d3c245394b0ebd7fa9645ac50d8d`. Invocation: `D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\im04-profit-attempt-v6\root-launch.json`, SHA-256 `df827fc70c8b63291c7b8b98e9179ae76e92eb3356df4f994d7e5d4da2fa43be`. Parent failure and genuine sparse progress remain in that root. Later read-only inspection found 900 committed source events; that is distinct from the last published raw/ACK checkpoint and is not a financial pass.

## Concrete dependency

`FinancialAggregateBootstrap.PrepareAsync` sends every prefix row through the genuine native driver/source owner before `PrepareConfigurationAsync`. That normal source owner reloads its latest checkpoint and emits a full session checkpoint for each source command. The journal requires actual source-command commit before native ACK. The immutable workflow context does not eliminate this separate financial-source warmup.

This is not a strategy eligibility failure or another six-month history rebuild. The normal C# snapshot workflow has separate in-memory qualification, and earlier four-strategy research parity remains qualified to its original scope. The incompatible cost is this reused financial adapter's per-case source persistence. FinancialPersistence.md explicitly retains owner-state persistence as a component exception; it does not claim a new resident source owner.

Read-only API review found no existing financial prepared-prefix import port. Historical archive import marks sessions completed/historical. Native checkpoint export contains native-only state, not source-journal ownership proof; financial IReplayMarketEpoch has no restore port. Initial sequence/ordinal coordinates do not satisfy the current-run committed-association and ACK requirements of FinancialProtectionNativeBinding.RequireActualPrefix.

The earlier false progress timeout and incorrect journal source selection are corrected. They are not explanations for this genuine budget failure. No unmeasured speedup is claimed.

## Choices before further financial execution

| Direction | Consequence |
|---|---|
| **Recommended minimum C# scope: a new short SyntheticControlled source fixture** | Preserve the complete V33 fixture/evidence unchanged. Independently author and qualify a shorter complete case, with normal initial zero coordinates, genuine derived ITIs/native publications and independent expected entry/exit/costs. Keep the same workflow, risk, single actor, protection and emulator, and keep 120 seconds. Do not truncate V33 and claim equivalent coverage. This changes IM00's frozen fixture selection and must be explicit before execution. First verify all warmup, ATR, wave, clock and financial readiness requirements; the new fixture is not already qualified. |
| Keep 120 seconds | Design/qualify a prepared-source import/reuse adapter separating immutable preparation from fresh financial state. Ownership, provenance and native/source admission require an explicit contract; copying state or fabricating ACKs is unacceptable. This is additional C# adapter work, not another cache getter. |
| Keep the reused financial-source contract and minimize more C# work | Select a larger finite budget for financial C# proof, retain safeguards and report actual timing. This cannot be called a 120-second pass; a new ceiling must not be silently chosen. |
| Move financial proof to Rust | Retain C# research/nonfinancial qualification. IM04/IM05 and the financial repeat stay unaccepted; this does not complete all nine milestones. |

A new prepared-source adapter must specify original data/code pins; frozen cutoff/availability; source scope versus fresh case financial scope; native generation/ordinal continuity or qualified prepared-source admission; prefix reuse without trading-state reuse; genuine post-cut source/exit processing; unchanged financial authority/commit checks; independent profit/loss oracles; and actual cold/warm measurements. Do not build a broad recovery/feed framework to bypass this gap.

## Cleanup qualification

The original-context cleanup reused the actual failed causal frame, then retained with `PRETRADE.PARTIAL.ACTUAL_BOUND_OPENING_REQUIRED`: opening/funding is bound only after the prefix. That cleanup API cannot prove its expected opening at this earlier stage. This is separate from exposure. Actual read-only checks found zero orders, fills, positions, financial receipts, encumbrances and decisions; empty outbox; and idle database sessions. Exact-scope operator quiescence must preserve a full dump and files, keep failed/unjoined evidence and make no financial-reconciliation/managed-disposal claim.

The user's isolated-test authorization remains; the missing item is a coherent source/performance contract choice. No live trading, budget relaxation or bypass is authorized by this note.

## Completed preservation and stop

V6 was operator-quiesced after fresh authenticated source-only/zero-material checks. The full private database dump and **3,048 files** are preserved; no database or file was deleted. Exact child/native/NATS/PostgreSQL/parent processes stopped, and private ports 16432/15222 were independently verified closed. The original controller ledger is unchanged. This does not claim managed disposal, financial reconciliation or controller retirement.

Proof: `D:\IFM\Backtesting\InMemoryCSharp\20261224T204920Z\operator-quiescence-v6-540db1ed1d8a41f49de3556c05ccebbf\operator-quiescence-proof.json`. Updated direction is pending; no new case or budget has been selected implicitly.
