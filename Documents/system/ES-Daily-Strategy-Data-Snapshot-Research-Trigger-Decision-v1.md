# Research parity: source-trigger decision

**Revision:** 1.1, approved for isolated implementation and research qualification.  
**Status:** The user authorized updating the new harness to use ITI signals and price observations like legacy research, and to verify all four strategies through the same C# workflow. Implementation is in progress; no all-four parity pass is implied. DR1/SB1 preserved; Development and financial lifecycles stopped. Overall acceptance remains 12/20 (60%).

## Verified conflict

Specification SRC-01 initially routes `FuturesItiSignalGeneratedCompleteEvent`; SRC-02 preserves the actual event identity and prohibits inventing another trigger. MB-04 requires this trigger's actual first crossing. RES-03 requires original first-event semantics in research comparison. The current ITI cadence does not guarantee a publication at that crossing.

The real C# source probe and independently reproduced legacy reference agree on these observations for ES20241220, 2024-12-04:

| Observation | Original row | Price / result |
|---|---:|---|
| Bull directional change | 111,724 | 6,083.75; locked threshold 10 |
| Bull ITI publication | 112,335 | 6,085.75; band anchor resets here |
| First 0.25-threshold crossing | 112,351 | 6,086.25; retained native crossing tuple exists |
| ITI at that crossing | 112,351 | Neither Bull nor Bear emits a signal: movement 0.50 is below the 2-point band |
| Next Bull ITI | 115,202 | About 199.997 seconds later; Selection reports `TS.MISSED_FIRST_EVENT` |

Legacy research checks entry fractions on every raw record even when the native signal is null. The new historical adapter truthfully emits workflow groups only for actual ITI publications. It therefore misses this legacy entry before the later quote/instrument metadata failures matter. This is not queue delay, missing price history or a false strategy rejection.

Evidence in the isolated candidate: `source-cadence-probe-v1/actual-source-cadence.json` under `.artifacts/research-parity/`, plus `.artifacts/research-parity-v15/first-observable-trigger-divergence-v1.json` (SHA-256 `fa655710658c5c6744aa791a912825ff4c49cf81f4f0220ff9a940449a529d41`). The latter pins the actual workflow trace, runtime bindings and reference. No expected trade was supplied to execution.

## Approved disposition

Keep every existing ITI evaluation and additionally publish **fact-only native milestone observations** into the same snapshot/workflow route. This preserves exact raw first-crossing semantics while leaving all eligibility, selection, composition and risk decisions in the five operators. A milestone is explicitly a different source event; it must never be presented as an ITI that actually occurred.

1. Update SRC-01/02 and the implementation contracts to admit the additional source-event kind. Preserve existing ITI identities and no-replay rules. Record this scope decision before changing either route.
2. Publish facts when existing native checkpoints first record Bull 0.15/0.25 crossings, Bear half-threshold crossings, or first extensions. Use the existing checkpoint tuples; do not copy eligibility logic or consult expected outcomes, time windows, enabled targets, guard results or account state.
3. Apply the same pure milestone extraction/coalescing code to normal source ingestion and historical ingestion. Each distinct raw observation yields at most one additional milestone event containing all simultaneous milestone facts. If an actual ITI already covers that observation, retain every ITI and avoid an unnecessary extra milestone event.
4. Give a milestone a truthful event type, source epoch/ordinal/clock, publication identity and versioned technical trigger identity. Live creation/availability come from the live producer; research creation/availability retain their separately declared model. Never reuse a fictitious ITI command/publication ID.
5. Capture all four immutable target snapshots unconditionally for the admitted event and enter the same C# command, five operators, group resolution and opportunity consumption. An extension/replacement at the same row still takes precedence under the existing rules; no retrospective entry or late retry is added.
6. Keep intent publication best effort and realtime. Recovery/catch-up may restore source/reporting state but cannot execute missed entries. Broker handoff and exit resilience remain separate financial-owner work.
7. Qualify exact-event, simultaneous-crossing/jump, ITI-plus-milestone, duplicate, incomplete-prefix and no-replay behavior. Prove the December 4 example from causal source data, then rerun the four complete diagnostic sessions and independent trade/candidate comparisons. No expected entry row becomes a runtime input.
8. Complete the original 499-session research scope, chronological aggregate comparison, reproducibility and owned research qualification. Bind the new source-event contract into the later normal-feed integration and UI/audit source-kind reporting; do not start Development or financial lifecycles.

## Alternative

Keep ITI-only evaluation and the strict no-late-entry rule. Compare and quantify the resulting missed trades as a distinct execution model. This can validate C# behavior conditional on actual ITIs, but cannot establish exact legacy raw-tick trade/P&L parity. Allowing a later ITI to enter would be a separate strategy variant and would change fills and P&L; it is not a parity fix.

The source-event expansion is approved. Preserve the original ITI band/cadence, native extension meaning, first-crossing timing, shared C# decisions and no-replay boundary. Price observations must use truthful source identities and no source eligibility checks. Quote-generation and authentic nine-contract definition bindings are already component-qualified; reuse their exact compatible evidence. Record normal dispatch and research dispatch qualification separately, and do not describe a shared extractor alone as complete normal-feed integration.
