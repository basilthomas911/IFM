# .NET 11 migration blocker fixes — 2026-12-10

**Follow-up:** The additional Storage defects recorded below have since been repaired; see [Storage gate repairs](NET11-Storage-Gate-Repairs-2026-12-10.md) for current results. The stopped-state description below is retained as the earlier execution record.

The two previously reported blockers are fixed and verified. Migration remains stopped at the broader Storage acceptance gate described below. Existing application targets remain .NET 10; Development was not restarted or promoted.

## Baseline repairs

- Execution-handoff tests select exactly the `OrderExecutionChangedEvent` descriptor and additionally assert that the distinct ownership descriptor exists. Their accounting, rejection, capacity-release and idempotency assertions remain intact.
- Workflow projection qualification checks the exact snapshot and committed ownership event types.
- The workflow ownership command handler was moved, without changing its body, into the conventional command-named `TransferWorkflowSubscriptionOwnership` class in the owning Command namespace. The typed-handler qualification now passes without exempting that command.
- Pricing fixtures use an explicit controllable clock. Their synthetic calendar covers both the valuation and expiry years. The same pricing-refresh test runs in September and on December 10, whose 24-day expiry crosses into 2027. No production calendar or pricing policy changed.

Verification: focused Trade cases **64 passed**, no failures/skips. The expanded baseline of ten unit assemblies reports **6,959 passed, zero failures, one skip**, including the recorded NoTrade checkpoint test with its existing hash-pinned local export. The remaining skip requires an actual native replay book; it is not reported as passing. Six primitive adapter tests are included in the Shared cohort and must not be added again to its total.

## Numerical compatibility

`Shared.Contracts/AlgoMath/DecimalCompatibility` preserves the .NET 10 conversion algorithm at demonstrated persisted-calculation boundaries. It handles double/single to decimal, decimal to double/single, significant-digit rounding, decimal scale/bits, negative zero, underflow and overflow. The implementation is adapted to public decimal/UInt128 APIs from the MIT-licensed .NET 10 runtime algorithm, with attribution and license retained. It does not globally replace numeric casts or change rounding policies.

Applied boundaries include Bollinger standard deviation, cached regime indicators, volatility tenor/variance conversion, and financial Sharpe calculation. The cross-runtime probe compares:

- **24,608 deterministic conversion cases**, with actual .NET 10 casts as the independent control. Decimal bit patterns and binary destination bits match the adapter under .NET 10 and .NET 11.
- Original Bollinger values, MessagePack bytes and SHA-256 hashes, 272 pressure decisions, 17 morning-fraction decisions, and quantiles.
- Cached ATR values/bits, volatility square roots and the complete sampled financial report against **archived original .NET 10 domain/shared binaries**, not just two copies of the repaired implementation.

All these comparisons match exactly on actual runtimes **10.0.11** and **11.0.1**. The original baseline package and probe results were retained. Golden expectations were not rewritten.

Full solution Release build succeeds, with only the two retained native Installer-registration warnings. Extended comparison-probe builds report zero warnings/errors. This closes the demonstrated decimal/hash blocker; it does not establish the entire M2 numeric/site, host-lifecycle, configuration, native or UI acceptance matrix.

## Additional Storage qualification blockers

Continuing the M0 gate uncovered failures not covered by the earlier unit-only baseline:

1. **Historical ES session wire shape:** `EsDailyDurableContractWireTests.Actual_frozen_v10_event_log_payloads_remain_byte_identical_with_new_required_metadata` reads the frozen original successfully, but reserialization changes its nested session-definition array header from 31 to 32 entries. `EsDailySessionDefinition.InputRecovery` is now key 31. The same failure reproduces using the **original pre-fix .NET 10 Storage test package**, so the numeric adapter did not introduce it. Do not remove recovery state, replace the historical fixture or relax the byte-identity assertion to promote .NET 11. Historical wire-shape compatibility requires its own verified correction.
2. **ConfigurationDb conventions:** context-level argument validation, SQL catalog documentation/formatting and missing public parameter/return XML documentation fail their existing checks.
3. **EventSourceDb parameter binding:** `GetNamedCheckpointEventLog` has no matching SQL catalog field in the positional-parameter audit.

The broad Storage run was interrupted after these concrete failures were captured and the historical-wire failure independently reproduced. It has no complete passing TRX and is not counted as a completed suite. Its log remains available. No test host from this verification was left running.

Disposal chain formatting introduced by earlier PostgreSQL instrumentation was also identified and corrected, retaining the same provider calls, disposal order and `ConfigureAwait(false)`. The additional ConfigurationDb query-chain formatting was corrected. A fresh focused recheck passes **all ten persistence-chain convention cases**. These passing rechecks do not resolve the separate three groups of Storage blockers above.

## Evidence and remaining phases

Evidence root: `.test-results/net11-migration-blocker-fixes-2026-12-10/`.

- `baseline-repairs.trx`, `repaired-baseline-units.trx`, `decimal-boundaries.trx`.
- `compatibility-comparison.json`, `extended-comparison.json`, original-control and both-runtime model captures.
- `solution-build.log`, `extended-compatibility-build-verified.log`.
- `storage-chain-verified.trx`, `original-wire-failure-recheck.trx`, and the incomplete `baseline-storage-integration.log`.

M0 and the full M2 gate remain incomplete because of the additional Storage failures. M1 toolchain preparation remains in place. M3–M9 have not been promoted. Preserve the original data/history and baseline packages, repair and rerun the Storage gate, then finish M0–M2 before retargeting existing production roots.

No paid data, live orders, strategy tuning, database/history migration or Application Backtesting run was performed. Unrelated pending changes were preserved; no completed-phase commit, deployment or full migration completion is claimed.
