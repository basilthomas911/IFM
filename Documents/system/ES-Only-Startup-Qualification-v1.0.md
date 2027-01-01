# ES-only startup with options and VX retained

Revision: 1.0. Status: implemented in the isolated integration candidate and qualified offline. Development remains stopped; IN04 remains deferred. No Databento entitlements were changed, live feeds started, financial lifecycles executed or application databases modified.

## Selected behavior

API base and Development settings select `TradingWorkload:Profile = EsOnly.v1`. The native host imports this setting from the API configuration directory. The API advertises the effective capabilities through the passive `GET /api/market-data/workload` endpoint; sanitized configuration evidence records the selected profile.

| Profile | ES futures | VX futures | Options |
|---|---|---|---|
| `EsOnly.v1` | Enabled, Daily snapshot workflow | Disabled | Disabled |
| `DailyFutures.v1` | Existing behavior | Existing behavior retained | Existing managed workload exclusions retained |
| `FullTrading.v1` | Existing behavior | Existing behavior retained | Existing behavior retained |

The new profile is additive. No options or VX implementation, archive, assignment or database row is removed. To restore the full workload later, explicitly select its profile and corresponding dataset/discovery settings; the ES-only Development configuration now lists GLBX only. Existing frozen replay packages retain their captured settings and identities.

ES-only operation keeps the current ES outright's trade stream, required top-of-book quotes, exact contract metadata, rollover discovery, indicator preparation, calendar facts, ITI events, snapshot decisions and independent financial controls. It does not substitute trade-only data for required execution quotes or remove ES readiness gates. The profile forces the Daily snapshot route even when the host has no Development overlay.

## Implementation boundaries

1. Shared workload policy provides explicit ES-only roots and VX/options capabilities. A separate `LiveEsOnly` contract requirement preserves the replay-only frame-clock requirement on `ReplayEsDaily`.
2. Managed contract reconciliation and discovery select ES only, advance expired ES to the eligible next quarter and preserve inactive VX assignments. Disabled VX requests fail before catalog/provider work.
3. The complete native host filters persisted/configured registrations before creating demand. Mixed ES/VX/options registrations produce one ES GLBX demand. Direct requests cannot bypass that restriction. Caller mutation cannot change an already-admitted startup plan.
4. The actual host startup sequence omits options background configuration and Treasury initialization in ES-only mode. Options evidence workers are not registered. Native recovery, option acquisition, broad definition discovery and non-ES history requests are guarded before provider operations. Disabled lanes are reported explicitly; an unexpectedly running excluded lane is rejected, not hidden.
5. API startup, stored indicator warm-up and indicator health skip VX term structure/bands. Historical series selection is ES-only. ES feed health, required ES indicators, VWAP and current ordered ITI admission remain required.
6. Standalone option-maintenance modes are rejected before database/provider setup. Dataset-wide instrument-definition maintenance skips its transport in ES-only mode; exact ES bootstrap/rollover remains available.
7. ES-only Daily completion dispatches the snapshot route while skipping older VX-dependent enrichment and derived-period work. Existing Full/Daily behavior remains available. Strategy entry, exit, calibration, cost and sizing rules are unchanged.
8. Market Outlook retains ES-derived controls and suppresses stale VX observations/derived volatility when disabled. Its wire model appends an optional `VxEnabled` field. eGui queries explicit capabilities before optional VX/options requests, keeps ES and ES-BB independent, and shows disabled/unavailable states truthfully. Missing capabilities suppress optional requests rather than assuming Full mode.

The supported ES-only live route is the remote complete native host. The legacy local managed epoch's ES-only `Start` and `Reset` reject before factory/delegate/provider calls; that older backend has not been silently qualified as an alternate ES-only route. Its code remains available to its previous workloads.

## Retained financial obligations

The startup options-restoration worker performs one cold read of saved registrations in ES-only mode. With no registrations it marks its admission check complete without loading/starting any options feed. If registrations exist, startup is blocked with an explicit reconciliation message. Rows are preserved; no implicit cleanup, replay or financial action occurs. This is conservative admission of the selected workload, not the deferred broker crash-recovery design or a complete broker-position reconciliation proof.

Financial state, broker accounting, submission/close durability and risk rules are unchanged. This task does not authorize financial execution. Current database state was not inspected or declared clear of retained obligations.

## Offline qualification

| Area | Result | Evidence |
|---|---:|---|
| Policy, discovery, ES rollover, authority and managed fallback | 40/40 | `D:/IFM/Backtesting/EsOnlyStartupQualification/policy-v1/results/es-only-policy-final.trx` |
| API readiness, startup orchestration, maintenance and retained-intent admission | 35/35 | `D:/IFM/Backtesting/EsOnlyQualification/results/es-only-startup-final.trx` |
| Actual native-host startup plan, source selection, request guards and service registration | 34/34 | `D:/IFM/Backtesting/EsOnlyQualification/native-startup-qualification.json` |
| Current analytics, snapshot ingress and Market Outlook | 33/33 | `D:/IFM/Backtesting/EsOnlyStartup/analytics/es-only-current-analytics.trx` |
| Focused eGui test selection | 6/6 | `D:/IFM/Backtesting/EsOnlyStartup/analytics-ui-qualification.json` |

Total: **148 passing focused checks**. The API dependency graph and native host build successfully. Native host build reports zero warnings/errors. Rust library/test compilation and generated-contract consistency checks pass; existing Rust warnings remain.

Native tests execute the same startup-plan path used by the host with recording callbacks. First start, repeat, recovery and ES contract replacement invoke ES activation and zero options background callbacks. No provider, NATS broker, PostgreSQL or financial execution is started by that fixture. The optional native-library constructor check did not run. This proves source admission and control flow, not exchange connectivity or a genuine live session without CFE entitlement.

An additional old completion-test class has nine failures in both current code and an isolated exact-Git-HEAD analytics-source build: 23 tests, 14 pass, the same nine fail. The per-test comparison is saved at `D:/IFM/Backtesting/EsOnlyStartup/analytics-baseline/outcome-comparison.json`. These pre-existing fixture/legacy-route failures are not counted as passed; this task does not claim the entire repository test suite is green.

## Preservation and remaining operational gate

Builds and test bundles are isolated under new ES-only qualification directories. The preservation receipt verifies 259 frozen/source/reference files against captured hashes with zero mismatches. DR1/SB1/V33/V8/R24, the selected research configuration and raw archives are not promoted, overwritten or requalified by this work.

The Development API/native/UI stack remains stopped. No installed Development package was promoted; use the matching new candidate builds when a future start is authorized. That later bounded operational check must confirm the effective profile, actual ES contract/quotes, zero active CFE/options lanes and the absence or explicit handling of retained unsupported obligations. IN04 scheduling/qualification remains deferred.

Disabling feeds does not cancel a Databento paid plan. Review/remove unused CFE access in the account only after the replacement package is ready for its intended use. CME ES futures and ES options share GLBX, so stopping options traffic alone does not establish a separate subscription-fee saving. No billing change was made here.
