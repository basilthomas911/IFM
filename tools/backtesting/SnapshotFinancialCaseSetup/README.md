# Owned Morning Bull financial setup component

This component is an explicit case setup coordinator, not a trading runtime or an executable admission. No host, database, native market process or financial lifecycle has been run for this component. `PaperOwnerReady` is always false: successful book initialization alone cannot authorize a trade.

## Input and invocation

The data-only `morning-bull-setup-blueprint.json` sets initial cash $100,000, contract margin $50,000, variation reserve $1,000 and one-side fee $1. The independent minimum opening requirement is $51,001. The original $50,000 opening/$50,398 closing oracle remains preserved; the separately authored $100,000 lifecycle fixture expects $100,398 after the same $398 net result. This component imports neither expected outcomes nor Accepted session decisions.

1. Authenticate the actual owned resource scope, run, numeric control generation and clock generation. Supply a frame-bearing `IMessageFrameClockIdentity` at the original November 4, 2026 case instant.
2. Resolve the four genuine Published ES/Daily catalog deployments with exact content hashes from the normal ConfigurationDb owner. `Materialize` creates only ordinary draft business models, binds these actual catalog references plus optional typed parameter versions/root assignment and all opening IDs into the frozen input identity. It performs no writes.
3. Pin that materialized input in the invocation manifest. Register its exact `FinancialCaseOpeningGrant` through `OwnedEmulatorSetupRegistration` before normal financial stores resolve. Keep `FinancialDevelopmentPolicy(false)`.
4. The named private facade invokes `FinancialCaseSetupOwner.ImportAsync`. All roster/payload/assignment validations happen before normal mutation APIs. Actual catalog publication/hash reads precede writes. Optional parameter versions use genuine Create then Publish and original operation/version readback; optional root assignment uses genuine Assign and actual assignment readback. No assignment is invented when absent.
5. `PrepareBookAsync` uses normal portfolio Create, policy Create/ActivateAndAssign, fund Create/Add, trade-template Assign, allocation/risk-envelope Delegate, portfolio/fund state commands, and ConfigureLedger. Source revisions are loaded from owning aggregates and original operation receipts are awaited.
6. The book starts Emulator/USD, migration-unqualified, spending disabled and development exemptions false. Only the exact normal OpeningBalance operation/source/frame can use the scoped backtesting capital authority. Normal reconciliation and QualifyBacktestingBook establish actual committed qualification; normal financial authority preparation/refresh follows. The returned revision, journal ID, cash and reconciliation ID are actual reads, not authored values.

Construction performs no business work. The coordinator requires actual typed normal ports; there is no public service-provider escape. Per-source waits have finite physical 30-second limits and preserve rejection/timeouts. Source bookkeeping remains event sourced. A failed import is not declared rolled back; preserve its actual original receipts and owned resources for controlled recovery.

## Paper.Ensure requirements beyond this component

`EsDailyPaperOwner.EnsureAsync` needs the explicit Backtesting replay binding/clock, valid enabled workflow/execution flags and assignment revision, actual original `ParameterSetVersionPublishedEvent` (stream and event identity), matching root/children/catalog policies, actual qualified financial book/authority, broker account/flat-state evidence, actual standing grant, and actual deployment ownership found by the original portfolio reference. It does **not** require deployment phase Activated. Truthful Assigned metadata with explicit activation deferral and a separately activated CaptureOnly native source session are required; neither authorizes a fabricated Activated deployment or accepted legacy strategy decision.

The earlier `candidate:null` recommendation was incomplete: the existing disabled-owner activation guard also tests whether a legacy current candidate exists, so that call cannot bootstrap a fresh snapshot owner. The separately qualified named snapshot bootstrap must share the normal financial ownership, book, grant and broker checks while removing the legacy eligibility dependency. Its standing grant owns capacity and ownership only; the five snapshot operators decide eligibility. Until that new route is qualified and installed, successful setup is not Paper readiness.

The closed root integration now registers an initially denying opening authority before either container resolves financial stores. Only genuine normal prepared-history assignment and four actual Published catalog readbacks allow the one-shot case blueprint to bind its exact opening capability. The named importer uses normal commands and records actual results. The original authority and nondevelopment financial policy remain unchanged. No catalog hashes, assignment receipts, grants or book readiness are invented during registration.

The genuine metadata path is still coupled to legacy preparation:

* `BeginEsDailyDeploymentCommand` rejects CaptureOnly activation input.
* Deployment Requested calls normal `CalculateEsDailyGuardCommand` over the complete prior six-month calendar roster and verifies the actual guard event.
* PortfolioPublished→Assigned calls `ActivationAsync`, which reads actual history and five prior eligible sessions before recording Assigned preparation.
* `PublishExecutionAsync` uses genuine published market permissions/catalogue ownership. These checks are not bypassed by importing a root parameter version alone.

## Prepared-history reuse evidence and remaining compatibility gate

The original preserved v13 preset references `E:/IFM/Backtesting/prepared-history/dr1-daily-futures-clockfix-20261217/a3829ce3aeddc7ac05ac100f87ee6810cc089338f3473128d108fee7a3379c1b.json` (461,111 bytes; SHA256 `ca56311c456df713ef6cfdcbcc8f9b69fbdba23039de911ab0d73e0e0daeb0fd`). It contains 133 prepared feature entries derived from 58,426,824 original rows. Original manifest SHA256 is `b6062fe13d1a8df630c7e549b1a10bc62915c1f6383e5ab0198485e7919befc4`; original calculator identity is `300499be8142edfbd874e2793117e0b481f439ea13007cbc7b1d6ea867a628d1`. Its original completion event/log/stream fields are intentionally empty: new genuine import commands must create new original receipts in the fresh book scope.

`PortablePreparedHistoryArchiveReader` already supports verified original manifest/raw locator bindings and normal ImportEsDailyArchiveSessionCommand, avoiding feature recomputation. However `EsDailyPreparedHistoryFixture.Load` pins a full-assembly/runtime implementation fingerprint. Changed assembly bytes require a separately reviewed compatibility receipt proving relevant algorithms/schema/clock semantics unchanged, or consuming the original separately pinned calculator owner. A full assembly hash difference alone is not proof of semantic change. No hash override or regenerated six-month data is authorized by this component. The compatibility proof and subsequent actual import/guard/deployment/grant readiness remain separate gates.

## Qualification scope

Eight focused tests cover exact current-frame/original-origin opening authority; wrong amount/source/live book/frame rejection; wrong run/generation/underfunded grant rejection; duplicate capability registration; unchanged nondevelopment policy; exact four catalog roster/hash and assignment pair prechecks; authored funding; and refusal to materialize from absent actual catalog definitions. These are pure/file/controlled-port component checks, not observed financial initialization, submission, fills, accounting, close, flat state or final lifecycle readiness.
