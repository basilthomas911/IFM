# Application / Research day review (B7)

`Compare-BacktestingApplicationResearchDay.py` is a file-only initial manual-review tool. It never calls an API, database, actor, process, UI, broker, or market-data provider. Existing research and repeat comparators remain unchanged. This version's CLI is pinned to the predeclared Nov4 baseline SHA `64de2b0d7d05a9ae995a432353bc0c63e731c005cfda1e5b84d3959879264fde`; a retuned-baseline override is rejected.

After an actual successful joined full-day run and original preservation:

```powershell
python scripts/Backtesting/Compare-BacktestingApplicationResearchDay.py `
  --baseline E:/IFM/Backtesting/qualification/20261206/nov4-2026-research-full-day-predeclared-baseline-v3.json `
  --expected-baseline-sha256 64de2b0d7d05a9ae995a432353bc0c63e731c005cfda1e5b84d3959879264fde `
  --backend-report <ORIGINAL-Passed-joined-Verify-report.json> `
  --results-data <EXACT-copied-immutable-final-Results-revision.json> `
  --report <NEW-comparison-output.json>
```

Do not pass a position-page response as `--results-data`. Pass the full immutable Results file containing scope/sessions/trades/journals/dailyEquity. Its descriptor byte length/SHA and self-revision must match the original report. A copied retained artifact can be read after mutable retirement; its original pathname need not remain live. Input JSON is bounded at32MiB and duplicate/case-ambiguous keys/nonfinite numbers are refused. Output uses CreateNew and never overwrites originals.

## Evidence qualification

The tool reuses the supported accepted-repeat validator for original Historical Passed/Completed/joined authority, start-vs-Replaying operation identity, exact run/generation/request/target, preparation/admission readiness, runtime-package proof, actual accepted fill IDs/economics, immutable Results bytes/revision, final ledger revision/journal totals, one capital grant, financial/subscription/required-projection reconciliation and no pending/error/reserve/exposure counts. It then checks exact frozen source/preset/date/capital, current terminal stage, complete single frozen business interval and reported final clock, approved per-side commissions, oneES/globalnonoverlap, contract/multiplier, duplicate position/trade/fill/external IDs, selected frozen context arithmetic and DC/signal temporal fences. It performs no independent raw DBN cardinality scan and does not claim to authenticate original source-event payloads from these presentation files alone; original verifier/retained source evidence remains essential.

All money uses Decimal. Actual gross is signed accepted fill cash at multiplier50; commissions are deducted once, and actual capital+net must agree with both reconciled cash values and immutable journals. The actual model is passive executable BBO/TTL plus actual fees and0extra modeled slippage. Research raw trade entry/exit prices and explicit25USD roundtrip modeled slippage remain separate.

## Exact trade alignment

Key = `(policy, contract, DC UTC100ns anchor)`.

Research preserves its original positive9-digit nanosecond integer and uses `DCNs //100`, matching the owning .NET `UnixEpoch.AddTicks(ns/100)` representation. Actual offset-explicit timestamps retain all7 fractional digits. The discarded research remainder is visible in the retained raw nanoseconds; no rounding to a nearest event, signal, price or ordinal occurs. Missing or nonunique keys on either side remain explicitly unmatched. A100ns difference does not match. Real Application position/trade/decision/workflow/fill IDs are preserved; display indexes are not synthesized accepted authorities.

Matched rows include original research and actual accepted quantities/directions/times/prices/gross/fees/net/threshold/fraction/trailing distance, raw exit labels and frozen context/coverage. Unmatched rows retain the same facts. Different exit enum strings remain visible; the committed Application monitoring intent is not presented as independently authenticated closing-order causation. No particular H2 branch or entry indicator is inferred from an accepted trade.

## Review status and initial gates

`EvidenceReadyForReview=true` means the complete validated facts and diagnostic tables are available, including when numerics fail. `ManualReviewReady` requires EvidenceReadyForReview AND the initial net/integer-count numeric gates AND complete exact-anchor matching. Outside the±10% net band or with unmatched/ambiguous trades it is false. Context/exit differences and `AttentionRequired` remain separately visible even when that gate passes. All output always has `FinalAcceptanceQualified=false`.

Net gate is inclusive `abs(actualNet - frozenResearchNet) <= 0.10*abs(frozenResearchNet)`. For−200.94 the tolerance is20.094 and band[−221.034,−180.846]. Zero expected net is NotApplicable, with no invented denominator; negative/positive sign crossing is explicit. Integer count bands use `ceil(0.9*N)..floor(1.1*N)`, so expected3trades/1win/2losses/0breakevens require exactly3/1/2/0; a zero-policy count requires exactlyzero. These count results remain separate from the net gate. Material trade/context/exit/DD differences remain visible even if net is inside the band.

Cost bridge, without adjusting actual PnL:

`actualNet-researchNet = (actualGross-researchGross) - (actualFees-researchFees) + researchSeparateSlippage`

The gross delta may include selections, unmatched trades, prices and timing; it is not labeled pure slippage. Never add the research25USD again to actual BBO costs or tune fills/settings to hit the band.

Closed-equity drawdown uses chronological fully closed trade net PnL, with initial net equity0 and fees once. It is separate from intratrade marked drawdown; absent authoritative intratrade equity is unavailable, never replaced with sampled charts. One-day review does not establish meaningful daily-return Sharpe. The first5minutes native-only strategy initialization and all frozen input/state/model limitations remain in the report.

## Qualification limits

Local tests are explicit synthetic hand-math/adverse file fixtures, not actual trading/history proof. They cover exact anchor precision/missing/nonunique keys, Decimal inclusive/zero/sign gates and integer counts, gross/cost differences that survive a net pass, identity/hash/duplicate/future/context/journal/capital/oneES/exposure/source-range failures and CreateNew output. No actual genuine full-day result has been compared during authoring. The active run remains Root-owned; run the comparator only against its eventual original successful joined evidence. Failed/Stopped/no-trade/unqualified Results are rejected rather than relabeled successful review.
