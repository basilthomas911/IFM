# .NET 11 migration execution — 2026-12-10

Historical execution report. **The original blockers below were subsequently fixed**; see [latest fixes, verification and newly discovered Storage blockers](NET11-Migration-Blocker-Fixes-2026-12-10.md). Migration is not complete. No existing application target framework, running Development package or data owner has been promoted. The isolated comparison probe deliberately targets both runtimes.

## Work completed

- Preserved original contents and SHA-256 hashes for 313 project/solution/build files under `.test-results/net11-migration-execution-2026-12-10/source-before/` and `source-before.json`. This is source rollback evidence, not a database or deployment backup.
- Initial full-solution baseline restore found NU1903 for `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.10. Applied the documented servicing fix **10.0.16** to its seven direct project references. No audit suppression or warning-policy change. The advisory explicitly identifies these standalone package versions independently of runtime servicing: [GHSA-ffhp-5cmr-mj35](https://github.com/advisories/GHSA-ffhp-5cmr-mj35).
- Full solution Release build passed using isolated artifacts and live Databento support disabled. Zero errors; two retained Visual Studio Installer-registration warnings. Evidence: `baseline-serviced-build.log`.
- Executed nine baseline unit assemblies on .NET 10: **6,514 passed, 8 failed, 2 skipped** out of 6,524 discovered cases. This is not the full mandatory integration/release inventory. Evidence: `baseline-units.trx`.
- Reran the affected classes independently in a fresh .NET 10 test process: **38 passed, the same 8 failed**, zero skips. Evidence: `baseline-failures-recheck.trx`.
- Reran the initially skipped recorded NoTrade test with `IFM_RECORDED_NOTRADE_DIRECTORY` pointing at the existing local, hash-pinned `.test-results/recorded-notrade-20261204` export: **1 passed** on isolated infrastructure, no live data. Evidence: `baseline-recorded-notrade.trx`. This covers one initial skip; it is not counted as a new distinct baseline case. The other skip requires an actual native replay book and was not claimed as passing.
- Added `scripts/Verification/Net11CompatibilityProbe/`, an isolated old/new runtime control referencing unchanged application libraries. Its Release build passes with zero warnings/errors. Inputs are parsed from JSON at runtime to avoid constant-folding ambiguity.

## Blocker 1 — .NET 10 baseline is not green

The following eight cases fail before application retargeting:

| Area | Cases | Observed failure |
|---|---:|---|
| Broker execution progress/rejection handoff | 5 | `ProjectionDescriptors.Single()` throws because more than one descriptor exists. Three progress variants and two placement-rejection variants reproduce. |
| Workflow projector qualification | 1 | Expected event-type list contains only the state snapshot, while the implementation also projects `WorkflowSubscriptionOwnershipTransferredEvent`. |
| Workflow typed-command qualification | 1 | The checked handler list does not account for `TransferWorkflowSubscriptionOwnershipCommand`. |
| Iron-condor monitoring pricing | 1 | Captured spread pricing stays null; diagnostic is `CalendarCoverageUnavailable;Calendar`. |

The first seven failures involve tests/qualification expectations disagreeing with the current code structure. They do not by themselves establish a broker or workflow production defect. The pricing failure requires checking the fixture's clock/calendar evidence. Neither should be bypassed or silently accepted as migration success. Repair and verify the baseline separately before using it to qualify runtime changes.

Relevant sources:

- `TomasAI.IFM.Domain.Trade.UnitTests/TradeFlow/BrokerExecutionHandoffTests.cs`
- `TomasAI.IFM.Domain.Trade.UnitTests/Strategy/Workflow/IntrinsicTime/IntrinsicTimeStrategyWorkflowGateQualificationTests.cs`
- `TomasAI.IFM.Domain.Trade.UnitTests/TradeFlow/IronCondorMonitoringInputReaderTests.cs`

## Blocker 2 — actual .NET 11 arithmetic changes persisted-value hashes

Both probes received byte-identical input JSON. Their recorded CoreLib paths and framework identities confirm genuinely different runtimes:

- Control: Microsoft.NETCore.App **10.0.11**, target `.NETCoreApp,Version=v10.0`.
- Candidate: Microsoft.NETCore.App **11.0.1**, target `.NETCoreApp,Version=v11.0`.

On 17 runtime-parsed numeric inputs:

- All **272 failure-conditioned pressure decisions** match.
- All **17 morning entry-fraction decisions** match.
- The tested linear quantiles match.
- The actual `FuturesBbAccumulator.PopulationStandardDeviation` outputs differ, and serializing those outputs produces different MessagePack bytes and hashes.

Example: the control produces decimal `0.05`; runtime 11 produces `0.0500000000000000027755575616`. Another control output `0.0816496580927726` becomes `0.0816496580927726089971230294`.

This is consistent with the documented .NET 11 floating-point/decimal conversion changes. It is not an old-record read failure or proof of data corruption. A narrowly tested compatibility adapter is required at demonstrated calculation/persistence boundaries before promotion under this plan's exact-output/hash policy. It has **not** been implemented or accepted in this execution. Related numeric sites and broad boundary coverage remain pending. See [Microsoft conversion compatibility guidance](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/decimal-biginteger-floating-point-conversions) and [rounding guidance](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/math-round-digits).

Evidence: `net10-probe.json`, `net11-probe.json`, `compatibility-comparison.json` and `compatibility-build.log` under `.test-results/net11-migration-execution-2026-12-10/`.

## Phase status and resumption

- **M0:** blocked by the reproduced baseline failures. Owner/disposition review, package-asset audit, complete mandatory baseline and persistent-owner/deployment rollback evidence are not complete.
- **M1:** existing SDK 11.0.101/C# 14/manual-workflow preparation remains; complete launch/F5 qualification is pending.
- **M2 preflight:** both runtime probes execute, but exact accumulator/hash compatibility fails. Full compatibility matrix remains pending.
- **M3–M9:** not implemented or promoted. No existing production root/library was retargeted. No Development cutover, writer fencing or rollout/rollback rehearsal was attempted.

Resume by repairing the baseline failures without weakening the intended assertions, passing the affected and full baseline cohorts, then implementing/verifying the minimal numeric compatibility boundary and completing the remaining M0–M2 checks. Continue through dependency-safe application/library waves only once those gates pass.

All work used local/synthetic/recorded inputs and isolated build/test resources. No paid data, live orders, schema/history migration, strategy tuning or Application Backtesting run was performed. Unrelated pending changes were preserved. The security-package prerequisite and comparison-probe changes remain pending; no passing phase commit or deployment is claimed.
