# Data-driven application backtesting with development parity: functional specification

**Version:** 1.2  
**Date:** 2026-12-16  
**Status:** Proposed implementation/acceptance contract; no implementation or runtime qualification claimed.  
**Design baseline:** [Design revision 1.3](Application-Backtesting-Data-Driven-Development-Parity-Design-v1.md).  
**Current authorization:** Documentation only. Application testing remains stopped. No application code changes, builds, deployments, commits or pushes are authorized by this document.

**Revision 1.1:** Resolves the seven specification-review gaps: one total ordering rule, pending financial effects at Stop/EOF, control conflicts/ownership, configured margin terminology, retained result views, declarative regression stimuli, and publication-specific reconnect. The [implementation plan](Application-Backtesting-Data-Driven-Development-Parity-Implementation-Plan-v1.md) is future work only. Existing runtime blockers remain open.

**Revision 1.2:** Aligns the six implementation-plan review resolutions: provisional versus supported validation, integration-ready versus actual acceptance, supervision before startup, versioned packaging, persisted-control compatibility and explicit matrix-demand/invalidation gates. These are unexecuted requirements; testing and application changes remain unauthorized.

## 1. Purpose, authority and terminology

Run the normal trading application over immutable recorded or authored input data, preserving the selected development reference's strategy and financial implementation, enabled features and UI semantics. The harness supplies data, time and isolated environmental interfaces. It must not make trading decisions or change application code to satisfy an expectation.

This specification consolidates the revision 1.1 design and the retained requirements identified in its section 25. Current user direction takes precedence. Earlier documents' historical implementation status, build/runtime versions and reduced proof profiles do not define the current baseline. No unresolved conflict may be settled implicitly by an implementation.

| Term | Meaning |
| --- | --- |
| Reference | An accepted development build, resolved configuration, feature/service graph, producer/API capabilities and published policy/assignment baseline. Production requires a separate reference and qualification. |
| Case | A versioned immutable package of reference/configuration/source/starting-state/execution/resource inputs and independent assertions. A case ID identifies data, never an execution algorithm. |
| Attempt | One accepted fresh run with its own operation identity, generation, resources and mutable state. Redelivery of one Start is the same attempt. |
| Cut / watermark | A business-time/source-sequence boundary with its required due-now causal work acknowledged. Wall-clock time is separate. |
| Complete coverage | Every transitive dependency of every enabled reference component has declared supported inputs/APIs/preparation/readiness and sufficient causal source coverage. |
| Submitted | Verified committed single-actor acceptance/submission evidence linked to the exact workflow/candidate/authority and accepted broker order; distinct from risk approval, fill and close. |
| Happy lifecycle | A case with expected valid workflow outcomes and an actual strategy-driven opening and closing trade, reconciled financial state, UI parity evidence and completed worker join. A loss is valid when expected. |

Normative **shall** requirements are identified below. Proposed component/artifact/schema names are implementation targets. A requirement is not satisfied by creating a report that merely declares itself Passed.

## 2. Reference integrity and scope (PAR)

| ID | Requirement |
| --- | --- |
| PAR-01 | The harness shall pin the accepted reference's source revision/modifications, managed/native/UI binary hashes, build/runtime/schema versions, resolved nonsecret configuration, published policies/assignments and capability registry before an attempt. An unreviewed dirty development tree shall not silently become the reference. |
| PAR-02 | The harness shall execute the same strategy/financial calculations, eligibility rules, freshness/expiry checks, stage transitions, sizing, submission, monitoring and accounting selected by that reference. Case-specific branches, fabricated stage results/receipts, direct insertion of accepted orders and recoloring initialization failures as valid No Trade are prohibited. |
| PAR-03 | All services/features enabled in the reference shall remain enabled, including required horizons, VX/options producers and background jobs outside the named trade assertion. `featuresUnderTest` shall select assertions only. Required unavailable behavior shall block qualification rather than be disabled. |
| PAR-04 | The harness shall emit a field-level configuration and service/actor/function/timer/subscription/UI-owner comparison. Each environmental difference shall identify its source, target, reason and verified contract. Unclassified behavior changes shall fail resolution. |
| PAR-05 | An explicitly authored, validated policy/configuration override shall produce a named reference-derived configuration variant with complete resolved differences. It shall not be reported as identical-policy parity. Strategy implementation and enabled-feature parity shall remain mandatory. |
| PAR-06 | If existing interfaces/composition cannot satisfy a requirement without modifying shared development source, preflight shall fail or the affected qualification shall remain unqualified with a recorded compatibility blocker. This does not introduce an additional controller outcome. Shared changes require a separate proposal, development regression evidence and newly accepted reference. Documentation of a blocker is not its resolution. |
| PAR-07 | The design's missing-parameter-to-No-Trade patch shall not be adopted as a successful preparation solution. Existing uncommitted work shall be classified before implementation; this documentation task shall not revert or accept it automatically. |
| PAR-08 | The reference strategy/financial/UI artifacts shall be checked before and after qualification. Harness changes shall not replace shared binaries unnoticed. Any changed artifact shall invalidate affected evidence until the new reference is accepted and requalified. |
| PAR-09 | A harness packaging owner shall deliver versioned controller/launcher/worker/native/runtime packages with source-to-artifact, dependency-path, discovery-path, API/ABI/schema/codec and accepted-reference hash checks. A supervised compatible bootstrap package shall precede full startup; a complete frozen candidate shall precede happy qualification. Mixed/unknown versions or shared artifact replacement shall fail closed. Bootstrap evidence shall retain its identity and not substitute for final-candidate startup/trading proof. |

## 3. Case package and configuration resolution (PKG)

### 3.1 Required schema

The root is `ApplicationBacktestCase.v1`, strict UTF-8 JSON with `schemaVersion = 1`. Every nested object has a pinned schema. Descriptors contain `role`, `schemaId`, `schemaVersion`, `contentId` or package-relative `path`, `bytes` and lowercase `sha256`. Bytes are positive integers; checksums are exactly 64 hexadecimal characters. Generated filesystem targets, capabilities and credentials are runtime bindings outside portable packages.

| ID | Requirement |
| --- | --- |
| PKG-01 | Required root fields shall be `schemaVersion`, `caseId`, `casePurpose`, `reference`, `capabilityRegistry`, `configurationBaseline`, `sources`, `startingState`, `executionProfile`, `resourceProfile`, `assertions`, `featuresUnderTest`, `time`, `evidenceKind` and `provenance`. `casePurpose` shall be HappyLifecycle, Functional or Regression. `overrides`, `reusablePreparation` and `orchestrationProfile` are optional. All list/string/object bounds shall be finite and declared by the schema. |
| PKG-02 | The loader shall reject duplicate JSON member names, unknown fields, wrong types/versions, missing required values, bad hashes/lengths, conflicting identities, unresolved references, nonfinite numbers, unsupported adapters and cyclic package references. It shall validate source bytes before use and prevent an in-flight file replacement from changing accepted content. |
| PKG-03 | Resolution shall be reference baseline -> pinned configuration package -> explicit validated overrides -> generated isolated bindings. Array replacement shall be whole-array; nested targets shall use exact typed identity operations. Duplicate/conflicting operations shall fail. No implicit recursive merge, unresolved latest value or machine-profile fallback is allowed. |
| PKG-04 | Every override shall include category, exact target, prior hash/value, new typed payload/value and reason. Only the categories allowed by design section 20 are permitted. Overrides shall not bypass activation, weaken freshness, alter enabled components or inject outcomes. |
| PKG-05 | The loader shall emit `resolved-case.json` plus origin/difference records for every effective field, including defaults from pinned profiles. Input UI shall display all material effective settings without secrets and lock them from accepted Start until terminal state. Environment/command-line values shall not override the resolved case silently. Schema/provisional validation shall be labelled separately from supported coverage validation; a provisional artifact shall not be accepted as an executable fully covered case. |
| PKG-06 | Money shall be exact decimal text with currency and financial role; ratios shall identify fraction/percentage; durations shall specify integer units; quantities/prices shall identify contracts, instrument and tick/price units. Product constraints and rounding shall come from the reference contracts. |
| PKG-07 | The approved one-contract futures setup shall distinguish configured test/emulator `marginPerContractUsd = 25000`, funding multiplier 2 and required allocated funding of 50000 USD. This is not an independently sourced exchange margin requirement. Any required broker/exchange margin observation shall be separately sourced/versioned with effective/known-at time, account/contract scope, currency and provenance, and applied only by the existing reference policy. Risk/loss limits, available cash and order notional shall remain separate; cases shall pin their approved risk variants without implicit percentage changes. |
| PKG-08 | Implementation shall deliver machine-readable package/nested schemas and one fully resolved, offline-valid Morning Bull profit package with all actual descriptors/hashes and sources. Documentation placeholders shall not count as an executable example. Test policy/window values shall be data published through normal owners, not embedded execution choices in named-case code. |
| PKG-09 | Overall evidence classification shall be Recorded only when all material inputs meet that class. Synthetic, date-shifted, approximated or otherwise transformed inputs shall retain source and transformation provenance and make the case SyntheticControlled. No historical-return claim may be inferred from controlled fixtures. |

### 3.2 Portable package roles

The complete example and subsequent cases shall resolve these roles: root case, reference manifest, capability registry, published configuration/catalog/assignment package, market/reference/calendar source manifest(s), fresh financial-state recipe, execution profile, resource profile, assertions and optional reusable history/seed descriptors. Shared content-addressed archives may be referenced without copying them into every package. No package may depend on a previous run's mutable stores or current user's operational plan files.

## 4. Dependency planning, data and APIs (DEP/DAT)

| ID | Requirement |
| --- | --- |
| DEP-01 | A harness-owned, versioned capability registry shall describe every enabled component's activation predicate, binary fingerprint, producer/consumer contracts, configuration selectors, required/optional dependencies, APIs, subscriptions, timers, preparation owner and readiness predicate. Existing application registries shall be used as authoritative sources where available. |
| DEP-02 | The planner shall resolve transitive dependencies to a fixed point from all enabled reference components. Reflection/service inspection shall cross-check coverage but shall not be claimed to infer complete semantic dependencies automatically. |
| DEP-03 | Unknown components, unsupported required APIs, stale registry fingerprints, unclassified optionality and unresolved dependency/readiness cycles shall fail preflight with a path from the affected component to the missing input. Required optionality shall be taken from the selected policy, not invented by the harness. |
| DEP-04 | Dynamic instrument/expiry/roll selection shall use a conservatively bounded, point-in-time source universe declared in the registry. The normal consumer shall select the instrument. An unbounded/unavailable universe shall block coverage, not select a convenient substitute. |
| DEP-05 | `required-inputs.json` shall identify producer, consumer, instrument role/contract, horizon/timeframe, schema/calculation/policy versions, sources, needed/available intervals, warm-up, maximum age, known-at/effective cut, API capability, preparation/readiness proof and conditional branch status. |
| DEP-06 | `runtime-capability-audit.json` shall compare actual component/API/source access with the resolved plan. Undeclared runtime access shall fail qualification and retain the access trace. Unexercised branches shall stay explicitly unexercised. |
| DEP-07 | Before final candidate freeze, the harness shall review the union of all eight cases' intended signal/exit paths, configuration variants, source schemas/timeframes/calendars, guard/pressure history and assertion/execution demands against supported capabilities. This shall not require executing other happy lifecycles before Morning Bull profit. Later unsupported demands shall return to the responsible implementation stage rather than enter the frozen matrix silently. |
| DAT-01 | Source coverage shall include all required trades, quotes/book depth, definitions/mappings/status/statistics, sessions/rollovers, indicator histories, VX analytics, option universe/pricing inputs where used, economic events/no-event coverage and financial marks/settlement inputs. Design section 7 defines the mandatory consumer inventory. |
| DAT-02 | Source validation shall check hashes, format/schema decoding, identity/mapping/economics, interval coverage, sequences/duplicates/gaps, timestamp semantics, listing/expiry/roll boundaries and consistency of related streams. Unknown or invalid required coverage shall fail; an empty dataset alone shall not prove no events. |
| DAT-03 | Source timestamps and causal availability shall remain distinguishable. Missing historical receive time shall use an explicit versioned availability model and disclosed evidence limitation. Data effective before T but learned after T shall not be exposed early. |
| DAT-04 | End-to-end cases shall feed supported original/authored market sources through normal indicator/ITI producers. Direct ITI/regime/selection-result injection shall be labelled component coverage and shall not satisfy an application lifecycle requirement. |
| DAT-05 | A historical market-data adapter shall implement every required API contract and normal subscription/epoch semantics reached by enabled consumers, including quiet subscriptions that legitimately receive no ticks. Required unsupported APIs shall fail preflight. EOF, market closure and source failure shall be distinct. |
| DAT-06 | Historical/reference/calendar/parameter imports shall use ordinary owning APIs/commands and validation. Seeded final workflow decisions, financial approvals, grants or broker receipts are prohibited. Initial financial recipes may establish fresh capital/authority only through normal owners. |
| DAT-07 | Compatible immutable prepared history may be reused only after source/version/fingerprint and causal state-equivalence validation. Each run shall obtain fresh import/calibration/business identities. Mutable orders, positions, financial history, grants and workflow state shall never be restored from another case. |
| DAT-08 | A changed source, policy, calculation, calendar or schema dependency shall invalidate affected preparation. Retain conservative assembly invalidation until an independently reviewed semantic fingerprint proves safe. Cache bypass or timestamp relabelling to obtain a hit is prohibited. |
| DAT-09 | Coverage and access shall be offline/provider-free during replay. Missing data shall not be filled from live feeds, current calendars or today's account. Source acquisition is outside this task; any later paid acquisition requires its separate authorization. |

## 5. Startup and readiness (RDY)

| ID | Requirement |
| --- | --- |
| RDY-01 | The controller shall distinguish source validation/import, normal application preparation/pre-roll, Ready at an admission cut and trading replay. Readiness shall refer to actual dependency/source revisions at a named business-time cut. |
| RDY-02 | Pre-roll coverage/start shall be derived from the complete normal producer chain, including completed bars, daily baselines and the first intended trade's requirements. Missing bars shall trigger more valid causal preparation or a diagnosed coverage failure; entry windows and signal timestamps shall not be shifted to compensate. |
| RDY-03 | During preparation, the replay driver shall process permitted source records and due logical timers and advance to the next required input after joining due-now causal work. It shall not wait for a future bar/timer while preventing the clock from reaching it. |
| RDY-04 | Normal application initialization/admission controls shall prevent warm-up orders. The harness shall not substitute its own strategy approval/rejection algorithm. Warm-up broker orders or financial trade postings shall fail qualification. |
| RDY-05 | Before first permitted consumer execution, readiness shall prove the required parameter generation/assignments, warm/valid indicators, subscriptions/feed epoch, prepared selection/composition and financial authority using their normal owners. A live process or registered timer alone is insufficient. |
| RDY-06 | Normal features that warm during trading shall retain reference behavior. Happy cases shall satisfy their required inputs at the declared assertion cuts; missing-configuration/required-data failures shall not be accepted as legitimate No Trade. An invalid normal Ready/admission transition shall raise BLOCK-02. |
| RDY-07 | Preparation progress shall be witnessed by a consumed permitted input/timer or changed dependency/readiness revision. Exhausted input, unresolved cycle, invalid source and physical no-progress timeout shall have distinct reasons. A physical deadline shall not change trading eligibility. |
| RDY-08 | Readiness evidence shall retain predicates, producing revisions/source cuts, outstanding dependencies, initialization signals and their admission disposition. The first-five-minute-indicator readiness scenario shall be a required acceptance case. |

## 6. Time, ordering and equivalence (TIM)

| ID | Requirement |
| --- | --- |
| TIM-01 | All strategy-facing .NET/Rust business clocks, timers, authority lifetimes, source availability and freshness/expiry checks shall use the existing run-bound clock/scheduler contracts. Physical supervision, I/O and shutdown budgets shall remain monotonic elapsed-time measures. All participating processes/DI containers shall agree on clock domain/generation. |
| TIM-02 | No process-global clock switch, rewritten source timestamp, enlarged freshness window or physical sleep shall be used to obtain eligibility. Existing message origin/serialization/hash contracts and old-generation fencing shall remain unchanged. |
| TIM-03 | Exchange value dates shall resolve through the pinned calendar/timezone into half-open source/trading intervals. Respect overnight sessions, early closes, DST, contract rolls and expiry. Ordinary replay inputs/timers at the exclusive end are not admitted to obtain an extra trade/exit. |
| TIM-04 | The execution profile shall pin `ReplayOrdering.v1` with one independent-root key: `(availableAtUtc, phaseOrdinal, declaredSourcePriority, sourceSequence, sourceId, recordOrdinal)`. Fixed phase ordinals shall be 0 reference/configuration/calendar, 1 market records, 2 scheduled broker responses, 3 ordinary scheduled work/timeouts. Priority shall apply only within a phase. Declarations contradicting source order or causal dependencies shall fail coverage; physical arrival order shall not break ties. |
| TIM-05 | Normal due-now causal descendants of a root shall run before selecting the next independent root, including a zero-latency response generated by that root; these descendants are not reordered as independent roots. Future/unadmitted-input dependencies shall register tracked deferred obligations and yield without being falsely marked completed. The driver shall drain eligible causal work before time advancement, preserve deferred obligations and diagnose cycles. UI/physical I/O scheduling shall not choose trading order; incompatible reference behavior shall be a blocker. |
| TIM-06 | The event audit shall retain source/cut/order/parent/completion-watermark relationships. Equality at entry, quote expiry, authority expiry, bar close and broker response boundaries shall use unchanged normal consumer comparisons. |
| TIM-07 | Repeated runs shall compare under pinned `BusinessEquivalence.v1`. Generated operational IDs shall normalize by one-to-one audited causal role, preserving order/multiplicity/relationships. Only explicitly listed environmental/physical fields may be excluded. Business times, policy, instrument, side/quantity, rule/outcome, execution/financial values and source positions shall remain compared. |
| TIM-08 | Money, quantity, tick-aligned execution price and discrete states shall compare exactly under their declared policy/rounding. Derived floating indicators may use explicit per-metric absolute/relative tolerances and producer versions; absent tolerance means exact. Retain raw and normalized evidence plus field-level differences. |

## 7. Environment and fresh-run isolation (ENV)

| ID | Requirement |
| --- | --- |
| ENV-01 | Reference capture shall cover JSON/profile files, command line, permitted environment variables, operational plans, user/machine lookups, provider endpoints, scheduled jobs and storage/publication destinations. Values/hashes and precedence shall be retained without secrets. Undeclared behavior-changing inputs shall fail parity. |
| ENV-02 | Development and Backtesting shall retain exclusive stack ownership under current V1 policy. Backtesting shall not stop, attach to, mutate or share Development/production database/keyspace/volume/account resources. Dedicated backtesting PostgreSQL, ScyllaDB and NATS shall retain isolated credentials/ports/scopes. |
| ENV-03 | Each accepted new Start shall create fresh run-owned database/principal, mutable namespaces, ledger/book/state, workflow/order/operation identities and authority/grant as appropriate. Aliases may match only within distinct isolated ownership scopes. New runs shall reject old-generation messages/leases/workers and cannot query prior mutable run output through current live endpoints. |
| ENV-04 | Every enabled service/job effect shall be mapped to immutable source reads, isolated mutations/publications, a supported historical/emulator adapter or declared physical diagnostics. Backups, capture, telemetry, discovery and account refresh are included. Unknown destinations or unsupported required effects shall fail with retained diagnostics. |
| ENV-05 | Live/IBKR Paper order destinations, network/live data fallback and operational Development paths shall be forbidden. Setting the environment to Development merely to bypass registration guards is prohibited. A missing safe composition seam shall be BLOCK-01/04. |
| ENV-06 | Start/reset shall resolve and verify exact ownership before destructive cleanup. Canonical source archives, unrelated resources and Docker volumes are outside the reset allowlist. Financial originals not yet preserved shall not be destroyed for the next case. |
| ENV-07 | Runtime execution shall not depend on prior user profile files, previous-case state or current workstation date. Credentials/capabilities shall remain runtime-only and shall not appear in UI or collected portable evidence. |

## 8. Control lifecycle and terminal behavior (CTL)

### 8.1 State contract

The controller shall expose phase and outcome independently:

| Field | Values |
| --- | --- |
| Phase | Resolved, CoverageValidated, ResourcesPrepared, BaselineImported, ApplicationPreparing, ApplicationReady, Replaying, Draining, Verifying, Joining, Stopping, RetainingFailure, Terminal |
| Outcome | Pending, Passed, Failed, Stopped |
| Reconciliation | NotStarted, InProgress, Reconciled, Unreconciled, Incomplete |
| WorkerDisposition | NotCreated, Running, Joining, Joined, Unjoined |
| EvidenceDisposition | Pending, Complete, Partial |

Worker join may complete before final independent verification; it shall not itself imply a Passed outcome. Terminal records retain the failure/stop reason, last consistent cut, operation/generation, original artifacts and outstanding obligations.

| ID | Requirement |
| --- | --- |
| CTL-01 | Validation/coverage failure shall retain failed validation diagnostics with no trading. If an attempt has been accepted its Outcome shall be Failed and a never-created worker shall be NotCreated; rejection before acceptance shall retain the request/validation result without inventing an accepted attempt or additional controller outcome. Any accepted attempt shall obtain exactly one terminal outcome. |
| CTL-02 | Start shall durably bind its operation ID to a canonical submitted-request fingerprint and, after resolution, its immutable resolved-case hash. Identical request redelivery shall return the same receipt without requiring unavailable source preparation again; the same operation ID with different canonical inputs shall return Conflict before reset/preparation. Generated runtime bindings shall not alter that fingerprint. A deliberate new Start shall create new identities and fresh mutable initialization. |
| CTL-03 | Stop shall be idempotent, close new admission and capture a final business/source cut. Only normal work already due at/before that cut and established durable effects may drain/flush within physical cleanup bounds. The clock shall not advance to obtain a later quote, acknowledgement, fill, cancellation or close. Pending later responses and exact obligations shall be retained with Incomplete reconciliation unless normal evidence proves completion. User Stop remains Stopped; it never counts as a completed happy lifecycle. |
| CTL-04 | Preparation, source, calculation or consistency failure shall stop admission, preserve original diagnostics and attempt reconciliation of already committed financial work before join. Cleanup success shall not turn Failed into Passed. |
| CTL-05 | Timeout shall produce Failed with phase/watermark and typed reason, reserve cleanup time and never extend business permission. No-progress and overall elapsed-time failure shall be distinct. |
| CTL-06 | Worker/controller loss shall close or verify closure of the trading admission fence and preserve the attempt/generation. Recovery shall acquire a new exclusive controller ownership epoch, authenticate existing worker/process start identity and resource markers, and reconcile/join that same attempt without issuing a new trading Start. Controller epoch and run generation shall be distinct; a previous controller shall lose mutation rights. If existing interfaces cannot prove fencing, recovery shall fail qualification with a capability blocker and preserved evidence. |
| CTL-07 | Normal EOF shall fix the last admitted cut inside the half-open interval, drain due normal work/established durable effects, and mark remaining exposure using qualified known-at executable evidence. It shall not advance simulated time beyond that cut to obtain later broker responses or a close. Outstanding accepted operations shall retain their commands, broker identities, scheduled effects and pending/unknown dispositions; they cannot be relabelled terminal. Unexpected open exposure or unresolved obligations shall fail a happy lifecycle. |
| CTL-08 | Unreconciled financial state, incomplete mandatory originals or Unjoined worker shall prevent Passed. Unjoined ownership or unpreserved material evidence shall block a subsequent destructive Start/reset until resolved. |
| CTL-09 | Terminal current-run output shall remain inspectable until the next accepted Start. UI reconnection shall query the existing attempt without starting another. A new run shall clear/fence prior run-specific panels. Preserved exports shall never be initialization state. |
| CTL-10 | Interrupted suite continuation shall revalidate completed original evidence and start remaining/retried cases with fresh mutable state, preserving incomplete attempts. Whole-run trading-state resume is outside this specification. |
| CTL-11 | Controller commands shall preserve scoped capability authorization and dedicated isolated endpoints. Invalid/unauthorized requests shall not prepare/reset/stop resources or disclose private capabilities. The protocol shall specify invalid input, unauthorized, unknown operation/run, conflict/stale revision and unavailable-owner errors using existing compatible status/error families. |
| CTL-12 | Start/Stop/reset mutations shall serialize under one exclusive controller owner. At most one active attempt may be accepted. Requests shall bind exact run/generation/expected revision; duplicate operation resolution precedes revision checking, while a new stale/foreign mutation shall fail without effect. Concurrent different Starts shall not allocate two active trading workers. |
| CTL-13 | Correctly revisioned Stop before terminal commitment shall make the eventual user-stop outcome Stopped, except a mandatory failure already established before terminal commitment remains Failed. Stop after terminal commitment shall return the applicable terminal receipt as a no-op. Stop/Start/reset races and control-owner loss shall have retained serialized control-journal witnesses. |
| CTL-14 | Original terminal records shall be immutable. Contradictory later evidence shall append an explicit qualification invalidation and prevent matrix/release acceptance without rewriting original events. Joined shall never imply financially complete: an accepted delayed response beyond the final cut remains pending, and only the existing normal Stop cancellation protocol may issue a cancellation at that cut. Unsupported preservation/fencing interfaces shall be blockers. |
| CTL-15 | Before an upgraded controller/package is used for application startup, deployed control schema/journal/receipt/codec/API/fingerprint/ownership versions shall be inventoried and a compatible reader/upgrade or explicit versioned-store strategy verified. Original records shall remain preserved. A new namespace shall not forget an old operation and execute it twice. Test identical legacy retries without sources, changed-payload conflicts, terminal/pending/unjoined records, ownership takeover and interrupted upgrade; unsupported formats shall fail closed. No shared application/financial-store migration is authorized by this requirement. |

## 9. Workflow, submission and financial requirements (FIN)

| ID | Requirement |
| --- | --- |
| FIN-01 | A read-only signal audit shall correlate every produced ITI identity/event kind/time/contract/horizon with normal admission disposition, analysis/execution role, assignment/session/policy, resulting workflow(s), stage evidence and terminal outcome. Observed, admitted and filtered/superseded signals shall be distinguished. |
| FIN-02 | Normal valid stage progression shall be preserved. Legitimately separate analysis/trading workflows shall retain their roles; the harness shall neither force all signals through all stages nor invent workflows to satisfy counts. Unexpected duplicate execution shall fail. |
| FIN-03 | A valid No Trade shall have an allowed normal rule/admission decision code and supporting input evidence. A reason string, missing parameter/configuration, unsupported API or invalid required data shall not qualify by itself. |
| FIN-04 | A green successful terminal trading pipeline shall be backed by the exact original committed reservation/outcome, verified receipt and broker acceptance linkage. Risk approval, candidate composition, or evidence acceptance alone shall not count as submitted. |
| FIN-05 | Submitted, filled/position-open and position-closed shall be separate facts. Each expected lifecycle shall use actual normal opening/closing order/fill/fee sources and configured strategy exits; no direct financial insertion, alternate backtest ledger or EOF liquidation is permitted. |
| FIN-06 | Per-case assertions shall check the expected policy/contract/side/quantity, opening and closing order/fill counts and allowed normal exit code. The whole isolated account/run shall have no additional unexpected orders/trades from other enabled strategies. |
| FIN-07 | Initial capital, account/book/fund assignments, limits, margin/funding and authority shall be established through ordinary owners using the case's typed inputs. Normal risk shall determine quantity/admission. Reserved margin is not P&L and funding is not order notional. |
| FIN-08 | Actual broker/emulator fills and fees shall reconcile with committed financial sources, cash, realized/unrealized results and exposure/capacity usage under the selected policy. Full-lifecycle cases shall end with expected flatness, released holds/capacity and proper grant retirement. Costs shall be counted once. |
| FIN-09 | Orders, fills, postings and financially material handoff outcomes shall retain normal durable/idempotent recovery. Current market-intent freshness/drop/supersession rules shall remain; expired intent shall not be recovered to manufacture a trade. |
| FIN-10 | Unknown acceptance/fill/accounting status shall fail the happy qualification and retain recoverable originals. A successful UI state or worker self-report cannot override an unresolved financial witness. |

## 10. UI publications and presentation (UI)

| ID | Requirement |
| --- | --- |
| UI-01 | Existing development UI components, normal captions/layout/tab placement, formatters and state/role semantics shall be reused. Backtesting Input/Output shall remain within its existing center workspace. No alternate strategy result formatter or fabricated market/display data is permitted. |
| UI-02 | Normal application publication contracts/producers shall be the primary isolated application UI route. An HTTP bridge may be used only after contract-equivalence proof and cannot replace an append stream with sampled latest state. Controller/results/evidence GET routes remain read-only observers. |
| UI-03 | Each publication shall declare latest-state, keyed-revision or append semantics and retain original identity, generation and revision/sequence. Duplicate delivery shall not duplicate append entries; stale updates and foreign generations shall be rejected. Exact decimals and timestamp meanings shall survive serialization. |
| UI-04 | Reconnect shall follow publication kind: latest-state obtains/replaces the current owner-epoch snapshot then newer revisions; keyed state obtains a complete key/revision snapshot then post-cut deltas/removals; append streams resume after an owner-epoch sequence with identity deduplication. No Start/trading command shall be issued. Expired history shall return an explicit gap/resynchronization response. UI delivery acknowledgement shall never acknowledge replay business work. |
| UI-05 | Console messages shall append in order using normal bounded retention and remain across refresh/worker retirement. Retained events shall be shown exactly once; complete original publication coverage shall be preserved independently. Cross-run retained console entries, if normal UI supports them, shall identify their originating run. |
| UI-06 | Market Outlook shall use current-session normal source publications/caches and reference captions/colors/formatting. Required ES/VX charts shall preserve ordered source-backed series, source UTC, Eastern display coordinates, session/date selection and bounded paging/reconnect history. A chart price alone shall not satisfy missing analytic inputs. |
| UI-07 | Strategy Updates/Details/Summary, Outlook, charts, calendar, console and health shall match the reference display contract. Preparing may show normal warming/loading; Ready/trading must have required coverage. Optional unavailable fields use normal explanations. Legitimate negative market colors/losing P&L shall not be mistaken for workflow failure. |
| UI-08 | Terminal workflow descriptions shall identify the decisive stage/policy/rule or verified submission status/reference. Order side/quantity/price basis, risk authority and subsequent fill/closure facts shall be traceable. A shared formatter that cannot express this shall remain BLOCK-03, not be rewritten only for backtesting. |
| UI-09 | Stopped/failed/retired observations shall remain inspectable as explicitly partial/historical. Observer errors shall retain last-good values and be visible; they shall not silently blank a panel or masquerade as a market-data failure. New accepted generations shall not mix old rows/Outlook/charts. |
| UI-10 | Acceptance shall combine deterministic publication/formatting checks, cursor/pagination/reconnect evidence and actual native UI inspection during replay. A screenshot or a backend Passed flag alone shall not prove UI/data completeness. |
| UI-11 | Latest/keyed snapshot-and-follow shall use an existing per-owner atomic snapshot/cut boundary or subscribe-and-buffer before snapshot acquisition, discarding deltas already represented and applying those beyond the retained cut. Reading a snapshot and subscribing afterward without such a boundary shall not satisfy delivery completeness. Unsupported boundaries shall be transport compatibility blockers. |
| UI-12 | Cursor/snapshot tokens shall bind owner epoch, stream, run/generation, schema and cut/revision as appropriate. Snapshot pages shall use the same retained cut. Invalid/expired tokens or bounded-buffer overflow shall explicitly restart/resynchronize; a bridge shall not invent a global atomic cut across independent owners/stores. |
| UI-13 | Keyed reconnect shall remove keys absent from a complete replacement or apply normal tombstones/deltas; append reconnect shall detect retention gaps and preserve exactly-once ordered display within retained coverage. A gap inside a mandatory happy-test assertion interval shall fail completeness; a regression may explicitly expect it. Test updates during snapshot acquisition, page boundaries and owner/generation replacement. |

### 10.1 Mandatory display states

| Phase | Required presentation |
| --- | --- |
| Preparing | Normal dependency-specific loading/warming; no claim that unprepared values are Ready. |
| Ready/trading | Required current-session cells/series, normal captions/colors, real workflow and appended status messages. |
| Valid No Trade | Actual allowed rule and stage explanation, role identified; no disguised configuration failure. |
| Submitted | Exact verified submission status/order or receipt linkage; not merely “accepted evidence.” |
| Filled/closed | Actual lifecycle facts distinct from submission, with normal financial results. |
| Stopped/failed/retired | Last-good retained output explicitly labelled partial/historical with known gaps/outcome. |

## 11. Independent assertions and coverage (AST)

| ID | Requirement |
| --- | --- |
| AST-01 | The versioned assertion schema shall identify assertion ID, exact case/role/scope, interval, expected relation/value/count, source roles, comparator/tolerance and failure explanation. Allowed operators shall be `Equals`, `Count`, `ExactlyOnce`, `NoUnexpected`, `LinkedTo`, `BeforeOrAt`, `WithinTolerance`, `Reconciles` and `EventuallyByCut`, with versioned typed operands, finite collection bounds and explicit failure/missing-evidence semantics. Unknown operators, executable code and side-effecting API access shall be rejected. |
| AST-02 | Assertions shall be evaluated read-only outside the trading process against hash-verified original inputs, committed source facts and owning read models. A worker's aggregate success report may be checked for consistency but shall not be the sole witness. |
| AST-03 | Each happy case shall pin intended ITI event kinds/roles/time, target strategy, expected order/fill/position lifecycle, allowed No Trade rule codes, exact expected economics/comparators, normal exit and no unexpected additional trades. Positive/negative P&L sign alone is insufficient. |
| AST-04 | Expectations shall be authored from fixture economics/reference policies independently of the observed run. Observed outputs shall never overwrite expected values automatically. Changed expectations are immutable input changes requiring review. |
| AST-05 | `case-feature-coverage.json` shall map all cases to requirement IDs, signal kinds, stages, horizons/indicators, enabled/exercised UI features and durability checks. Startup health shall not count as functional exercise. Missing required exercise needs a separate labelled scenario. |
| AST-06 | The first case shall be Morning Bull profit. Subsequent happy cases shall cover Morning Bull loss, Morning Bear profit/loss, Afternoon Bull Fade profit/loss and Afternoon Bear Extension profit/loss. All eight final acceptances shall use the same accepted final application/harness build with fresh state and verified reusable preparation. |
| AST-07 | A repeated Morning Bull profit attempt shall demonstrate normalized business equivalence, disjoint generated mutable identities, unchanged source/history content, and zero unnecessary historical recalculations on a fully compatible cache hit. |
| AST-08 | Negative dependency/configuration/source/cursor/boundary/isolation checks and existing financial-recovery/history-limit/interrupted-suite regression obligations shall be retained separately. Happy-case passes do not certify rejection/partial-fill/recovery/error scenarios or unrelated production behavior. |
| AST-09 | A mandatory happy/functional assertion failure shall make the attempt Failed even when financial reconciliation succeeds. Scenario Verdict shall be separately Passed, Failed or Incomplete. A regression expecting an actual Failed/Stopped attempt may have a Passed scenario only when outcome, effects, recovery/preservation and all assertions match; the attempt outcome remains unchanged. A happy lifecycle requires both Passed attempt and Passed scenario, with no fault waiver. Unexercised features/blockers shall remain explicit. |
| AST-10 | SchemaReady, CoverageValidated and IntegrationReady shall be separately evidenced from live acceptance. Verifier/result/UI implementation readiness may use supported contracts and labelled fixtures; the first happy lifecycle shall supply its actual submission/results/native evidence, not depend on that evidence existing beforehand. A per-requirement/candidate ledger shall retain outstanding runtime obligations until their actual scenarios pass. |
| AST-11 | A changed runtime harness/application/controller/worker/native/UI artifact, evaluator/runner or shared schema/registry/ordering/metrics implementation shall create a new final candidate and repeat required compatibility checks, startup/Morning Bull and the final eight-case matrix plus repeat on that identity. Input/assertion-only changes shall create new case hashes and rerun all dependent cases/comparisons, preserving unaffected proofs only after independent identity checks. Shared-input invalidation shall propagate through the retained dependency graph. Old results shall not be rewritten; execution-irrelevant documentation shall not change candidate identity. |

## 11A. Retained Backtesting result requirements (OUT)

These are required read-only Backtesting Output projections in the existing workspace, supplementing the normal development UI. They do not introduce an authoritative ledger or influence trading.

| ID | Requirement |
| --- | --- |
| OUT-01 | Progress/health shall show run/generation, phase/outcome, reset/import/preparation progress, UTC/Eastern time and value date, range progress, readiness/errors, worker/evidence and reconciliation state. |
| OUT-02 | Summary shall provide daily, monthly and whole-run periods split Long/Short with trade/win/loss/break-even counts, win rate, points, gross gains/losses, gross/net realized P&L, commissions/fees, average win/loss, drawdown, unrealized P&L and open quantity/exposure. |
| OUT-03 | Trade/fill drill-down shall show strategy, contract/legs, side/quantity, entry/exit/fill times/prices, original/revised limits, partials/state, points, commissions/P&L and original-source links. An order/fill/leg shall not be counted as a separate strategy trade merely to populate totals. |
| OUT-04 | Decisions shall show ITI/workflow counts by horizon/role, stage input evidence/results, chosen/No Trade rule codes, rejection/error explanations and actual submission linkage. |
| OUT-05 | Data/performance shall expose coverage/warm-up/gap/stale/invalid/definition status, input/import counts and throughput, business/physical durations, queue/barrier/stage/storage/observer metrics and cache use. |
| OUT-06 | Settlement/run details shall show initial/effective capital, fund allocations, cash/reservations, realized/unrealized/fee totals, open/unsettled exposure and reconciliation, plus frozen effective input and source/config/code/calendar/schema/execution/ordering identities. |
| OUT-07 | A pinned result-metrics profile shall define grouping, period assignment and arithmetic. Trade grouping and Long/Short classification shall follow the normal opening strategy position/exposure rather than closing-order side. Wins/losses/break-even shall use closed-trade net realized result after attributed fees; win rate shall be wins/closed trades including break-even. Average win/loss shall use the respective signed net-result totals/counts; empty denominators shall be N/A. Money shall reconcile exactly with authoritative sources and normal rounding; margin/funding/deposits shall not become trading P&L. |
| OUT-08 | Points shall retain instrument, multiplier, quantity and per-contract versus quantity-weighted units and shall not aggregate unrelated units. Qualified realized/marked equity and drawdown shall be separately labelled; the profile shall define period-opening equity, high-watermark and fee/flow conventions. Drawdown is prior qualified high-water equity minus current qualified equity, floored at zero under the declared scope. Missing required marks shall produce unavailable affected unrealized/equity/drawdown fields, never zero or invented interpolation. |
| OUT-09 | Results shall be current-generation only and read-only, with no placeholders from an earlier run. Totals shall equal their source-linked detail rows under the pinned metrics profile, with available/partial status explicit. Basic required views shall not be deferred as advanced research; statistical/optimization claims remain outside scope. |

## 11B. Regression orchestration and stimulus contract (STI)

| ID | Requirement |
| --- | --- |
| STI-01 | Regression cases may supply a pinned optional `orchestrationProfile`; HappyLifecycle cases shall require that profile absent or empty. A separate trusted harness orchestrator shall execute fixed declarative primitives, not assertions or strategy code. The profile shall identify purpose, bounded action IDs, owned target roles, trigger/parameters, expected attempt outcome and assertion references. |
| STI-02 | Supported primitives shall be RequestStop, observer Disconnect/Reconnect, named-adapter delivery Delay/Duplicate/Drop, TerminateOwnedWorker/Controller, declared adapter I/O fault, declared run-owned quota exhaustion and disposable validation-copy corruption before acceptance. Arbitrary commands/scripts, external targets and injected decision/financial outcomes are forbidden. |
| STI-03 | Triggers shall be a declared phase transition, source ordinal, business cut or supported named adapter boundary, with explicit Before/After edge where applicable. Physical elapsed triggers shall be restricted to supervision/outage tests, not market/eligibility decisions. Expected/observed P&L or trade success shall not steer an action. |
| STI-04 | Each action shall require a declared supported injection capability, authenticated run-owned process/resource identity, finite bounds and durable one-shot action/trigger/result records. Unknown/unsupported actions or triggers shall fail preflight; absent seams shall be documented blockers, not authority for shared application edits. |
| STI-05 | Dropping/delaying/duplicating financial delivery shall affect only the declared transport/acknowledgement attempt, not committed financial facts or originals. Source corruption shall use disposable pre-validation copies, never accepted canonical content. Quota tests shall target declared isolated quotas/adapters, not exhaust unrelated host resources. |
| STI-06 | The orchestrator shall retain actual trigger cut/phase/revision, target identity, action acceptance/effect, recovery and expected/actual outcome evidence. Reconnect/controller recovery shall not fire an action twice or start trading again. Failure to trigger a required action shall be Incomplete/Failed scenario coverage, not a pass. |
| STI-07 | Fault-regression acceptance shall independently verify expected failure/stop, financial/control safety and original preservation, without promoting the attempt to a Passed happy lifecycle. A pre-acceptance validation scenario may instead declare expected request rejection: verify its error, absence of accepted trading attempt/orders, permitted isolated validation-only effects and retained diagnostics rather than inventing a Failed trading attempt. The profile shall select the applicable expected-outcome branch explicitly. Action-trigger capability checks shall be separate from application lifecycle qualification. |

## 12. Resource and supervision contract (RES)

| ID | Requirement |
| --- | --- |
| RES-01 | A pinned resource profile shall provide finite positive phase/I/O/no-progress/cleanup/join timeouts, queue item/byte bounds, in-flight limits, process memory limits, database pool limits, disk/original/temporary-space bounds, page/response sizes and normal console retention. Missing/unbounded limits shall fail resolution. |
| RES-02 | Total Application validation shall not exceed 86,400 physical seconds per attempt, including validation, preparation, startup, replay, reconciliation, mandatory verification/retention and coordinated shutdown. Measurement shall begin at attempt validation entry before source preparation. The resolved case shall use a smaller explicit budget appropriate to its scope, with a positive cleanup reserve below the total. Phase retries shall not reset elapsed time. |
| RES-03 | Independent immutable fixture creation shall have its own identified budget/timing and be reported separately rather than hidden from elapsed work. Reuse shall report hits/misses/calculations/validation costs; invalid cache content shall never be used for speed. |
| RES-04 | Initial chart observation shall retain current bounds: one read in flight, at most two chart database connections, at most 2,048 points per response page and one periodic read per physical second with missed polls skipped. No accumulating catch-up tasks or observer use of an unbounded writer pool is permitted. |
| RES-05 | Current native diagnostic display bounds shall remain explicit: 16 charts, 64 series, 16,384 points per series, 65,536 total points, 2 MiB plots and 256 KiB metadata. These shall not authorize source/financial evidence loss or shared UI edits. A required view exceeding supported bounds shall need an explicit supported resource profile or blocker. |
| RES-06 | Required replay/financial work shall be backpressured or fail visibly at a declared item/byte/resource bound, never silently dropped to improve speed. Normal reference market-intent supersession/freshness still applies. |
| RES-07 | Disk preflight shall include staging, mutable stores, original retention, collection/compression/index scratch space and a declared free-space reserve. Runtime exhaustion shall stop admission and retain committed evidence within reserve, reporting incomplete artifacts; no automatic original/volume deletion is permitted. |
| RES-08 | Outputs shall include phase wall/CPU/allocation/I/O, queue high-water, observer impact, disk estimates/actuals and cache metrics. The first full-parity run establishes measurement baseline; no invented speedup target or disabled reference feature shall count as performance acceptance. |
| RES-09 | Enforcing owners for the declared time/I/O/no-progress/cleanup, queue/memory/disk and ownership/fencing bounds shall be verified before the first full application startup probe, not only before trading qualification. Controlled isolated fixtures may establish this initial supervision proof. Merely validating resource-profile values or promising later fault orchestration shall not satisfy the gate. |

## 13. Required evidence (EVD)

| ID | Requirement |
| --- | --- |
| EVD-01 | Each attempt shall retain resolved case/reference/configuration differences, schema/registry/input hashes, dependency/coverage/access reports, readiness receipts, history reuse/fresh-state evidence and event-order audit. |
| EVD-02 | Original ITI/workflow/actor/grant/reservation/submission/broker/fill/fee/financial/subscription/projection witnesses shall retain exact run/generation/source relationships and hashes. Raw source files may remain content-addressed references where existing retention rules permit; actual executable-quote witnesses remain mandatory. |
| EVD-03 | Assertion, normalization, UI publication/native observation, resource timing, outcome/reconciliation/join/evidence-disposition reports shall remain independently inspectable. Evidence shall identify unverified paths, source transformations, approximations and known limitations. |
| EVD-04 | Failed/partial attempts shall remain preserved with immutable identities and explicit missing-artifact lists. Material financial evidence shall be preserved before destructive cleanup. Exported originals shall not contain secrets/capabilities or be treated as a reusable trading snapshot. |
| EVD-05 | The matrix report shall reference all eight case proofs and the repeat, final artifact hashes, configuration variants, coverage requirements and unresolved blocker status. It shall not promote earlier reduced-scope financial passes to full development-parity acceptance. |

## 14. Acceptance scenarios and traceability

These are requirements for future verification, **not instructions to run tests during this documentation task**. Each scenario shall produce its independent assertions and original evidence; mock-only checks shall not substitute for required real isolated application runs.

| Scenario | Required procedure and pass condition | Requirements |
| --- | --- | --- |
| AT-01 Reference and environmental parity | Resolve an accepted reference/case; compare configuration, binaries and all enabled registrations. Reject undeclared environment/file overrides, disabled required features, operational targets, incompatible guards and mixed controller/launcher/worker/native/schema packages; verify accepted application hashes and actual discovery paths. | PAR-01..09; ENV-01..07 |
| AT-02 Package/dependency rejection | Validate the complete executable package; then independently remove a required input, corrupt a descriptor/hash, add an enabled unregistered component, introduce a dependency cycle and request an unsupported required API. Each invalid case fails before trading with dependency path; no fallback/No Trade masking. Provisional schema resolution must not count as supported coverage, and the eight-case demand union is reviewed before freeze. | PKG-01..09; DEP-01..07; DAT-01..06 |
| AT-03 Causal input and boundaries | Verify no future/known-later leaks, DST/session/roll/expiry and equal-time bar/ITI/quote/authority boundaries. Give roots from all four phases the same timestamp and conflicting within-phase priorities, vary physical arrival and prove one root order plus zero-latency/deferred causal-child behavior. Exercise quiet subscriptions, failure and EOF distinctions. | DAT-02..05, DAT-09; TIM-01..06 |
| AT-04 Readiness, first five-minute inputs and fresh setup | Start with valid causal pre-roll using real normal producers. Prove logical progression while initialization waits, required parameter/indicator/subscription/financial readiness at admission and zero warm-up orders. Remove the needed completed bar and require diagnosed failure. Verify fresh state/import identities and the enforced supervision/control compatibility/bootstrap package receipts that preceded this full startup. | RDY-01..08; DAT-06..08; ENV-03; RES-09; PAR-09 |
| AT-05 Timer/barrier/no-progress behavior | Register all required owners; exercise future timers and due-now children without deadlock. A deliberately unsatisfied dependency exhausts input or reaches the physical stall budget with its own reason, without changing strategy deadlines. | DEP-03; RDY-03, RDY-07; TIM-01..06; RES-01..02 |
| AT-06 Eight full happy lifecycles | Qualify Morning Bull profit first, then the other seven on the final accepted build. For each, verify intended signals/stages and allowed No Trade rules, exact submission linkage, expected side/quantity/orders/fills/exit/economics, no extra trades, flatness, durability, UI and join. | FIN-01..10; AST-01..06, AST-09..11; EVD-01..05 |
| AT-07 Normal UI data and state semantics | Inspect actual native panels against original facts; verify definitive role/submission text, loading/Ready/historical states and last-good data. Exercise latest/keyed/append reconnect with updates during snapshot acquisition/pages, removals, owner/generation changes and explicit gap/buffer-overflow recovery. No unreported missing/duplicate retained update or mixed-cut snapshot. | UI-01..13; FIN-03..05 |
| AT-08 Stop/failure/EOF/reconnect | Stop during preparation/replay and simulate source/calculation/reconciliation failure, crash, deadline, collection failure and unjoined worker. Place an accepted operation before the final cut with acknowledgement/fill/cancel response due afterward; prove no time advance/fabricated terminal event, preserve pending obligations and incomplete reconciliation. Existing normal cancellation is the only permitted cancellation path. EOF without expected close fails the happy case. | CTL-01..10, CTL-14; UI-04, UI-09; FIN-09..10; EVD-04 |
| AT-09 Repeat/cache/isolation | Repeat Morning Bull profit with compatible prepared history and fresh trading state. Verify original source hashes, cache-hit/no recalculation, disjoint mutable identities and no old-generation rows/messages/leases. Preserve a failed partial attempt and continue the suite with a new retry. | DAT-07..08; ENV-02..07; CTL-02, CTL-09..10; AST-07, AST-11 |
| AT-10 Deterministic normalized comparison | Run identical accepted inputs twice; compare normalized decisions/orders/fills/financial outcomes and source relationships under the explicit comparator. Retain raw differences. Inject a material relationship/value change and require failure. Verify an artifact change invalidates/restarts final-candidate qualification, a case-only change propagates to dependent proofs, and execution-irrelevant documentation does not change identity. | TIM-04..08; AST-01..04, AST-07, AST-11 |
| AT-11 Independent financial/recovery evidence | Validate original receipt/order linkage and financial reconciliation; reject absent/foreign/duplicate witnesses and risk-approval-only success. Verify configured margin/funding roles remain distinct from any required sourced broker/exchange observation and normal policy handles conflicts/insufficient funding. Retain financial recovery and execution-history-limit regression evidence. | FIN-04..10; PKG-06..07; AST-02, AST-08; EVD-02 |
| AT-12 Bounded work and observer delivery | Exercise declared queue/memory/disk/page/I/O limits, observer outage/cursor expiry/pagination, missed polls and total/cleanup budgets. Required work is backpressured or fails visibly, last-good UI and originals are retained, and no unbounded polling/hidden drops occur. Report measured full-parity baseline. | RES-01..09; UI-03..06, UI-09; CTL-05, CTL-08 |
| AT-13 Required result views and arithmetic | Compare all required output views to source-linked fixtures and actual lifecycle facts. Cover daily/monthly/run Long/Short grouping, closed/break-even/open trades, fees, points units, empty denominators, missing marks, equity/drawdown conventions, partial status and exact detail-to-total reconciliation. Projection fixtures may exercise multi-period arithmetic without claiming a multi-trade application replay. | OUT-01..09; FIN-07..08; PKG-06..07 |
| AT-14 Controller protocol and ownership races | Reject unauthorized mutations without side effects, reused operation ID with changed payload, stale/foreign revisions and competing active Starts. Exercise duplicate retries with unavailable source preparation, Start/Stop/terminal races, controller epoch replacement, old-owner fencing, same-attempt join and appended late-evidence invalidation. Verify legacy format/fingerprint/operation handling and upgrade interruption, including identical retries without original sources and fail-closed unsupported records. | CTL-02, CTL-06, CTL-08, CTL-11..15; ENV-02..07; PAR-09 |
| AT-15 Declarative orchestration | Validate/execute each supported owned action at its declared trigger/edge; reject unsupported capabilities, scripts, foreign targets and fault actions in a happy case. Prove one-shot recovery and no lost committed financial facts/canonical sources. Expected Failed/Stopped attempts retain their outcomes while independent scenario assertions may pass; missing required triggers are not passes. | STI-01..07; AST-01..04, AST-09; PKG-01..04 |

### 14.1 Design-review gap traceability

| Review gap | Design revision 1.1 | Specification requirements / scenarios |
| --- | --- | --- |
| 1 Dependency completeness | Section 17 | DEP-01..06; AT-01..03 |
| 2 Startup advancement | Section 18 | RDY-01..08; TIM-01..06; AT-04..05 |
| 3 Complete lifecycle | Section 19 | CTL-01..10; AT-08..09 |
| 4 Schema/overrides/units | Section 20 | PKG-01..09; PAR-05; AT-01..02 |
| 5 Independent assertions | Section 21 | FIN-01..10; AST-01..09; AT-06, AT-11 |
| 6 Determinism/comparison | Section 22 | TIM-01..08; AT-03, AT-05, AT-10 |
| 7 Hermetic environment | Section 23 | ENV-01..07; PAR-04; AT-01, AT-09 |
| 8 UI delivery/states | Section 24 | UI-01..10; AT-07..08, AT-12 |
| 9 Authority/resources | Section 25 | Sections 1, 12; RES-01..08; EVD-01..05; AT-12 |

### 14.2 Specification-review gap traceability

| Review gap | Design revision 1.2 | Specification revision 1.1 / acceptance |
| --- | --- | --- |
| 1 Conflicting same-time order | Section 26 | TIM-04..06; AT-03, AT-05, AT-10 |
| 2 Pending operations at Stop/EOF | Section 27 | CTL-03, CTL-07..08, CTL-14; FIN-09..10; AT-08 |
| 3 Control conflicts and ownership | Section 28 | CTL-02, CTL-06, CTL-11..14; AT-14 |
| 4 Configured versus exchange margin | Section 29 | PKG-06..07; FIN-07; AT-02, AT-11, AT-13 |
| 5 Retained result views | Section 30 | OUT-01..09; AT-13 |
| 6 Fault-stimulus boundary | Section 31 | PKG-01; STI-01..07; AST-09; AT-15 |
| 7 Publication-specific reconnect | Section 32 | UI-04, UI-11..13; AT-07, AT-12 |

### 14.3 Implementation-plan review traceability

| Planning gap | Design revision 1.3 / plan revision 1.1 | Normative requirements and acceptance |
| --- | --- | --- |
| 1 Case/adapter bootstrap | Design section 33; W02a/W02b, W04/W05 | PKG-05; DEP-03..07; AT-02 |
| 2 Runtime acceptance cycle | Design section 33; W07i/W08i/W09i -> W11/W12 | AST-10; AT-06..07, AT-13 |
| 3 Supervision too late | Design section 33; W10a -> W13a/W06 | RES-09; AT-04, AT-12 |
| 4 Build/package ownership | Design section 33; W13a/W13b | PAR-09; AT-01, AT-04, AT-14 |
| 5 Persisted-control compatibility | Design section 33; W03b -> W13a | CTL-15; AT-14 |
| 6 Later demand/invalidation | Design section 33; W02c, W12 return path | DEP-07; AST-11; AT-02, AT-09..10 |

## 15. Delivery gates and unresolved implementation blockers

Implementation order shall follow design phases P0-P7: preserve/classify current work; capture reference/dependencies/blockers; implement strict data package/adapters; establish full normal startup; prove UI/signal semantics; qualify Morning Bull profit; qualify all eight final-build lifecycles; prove repeat/reuse/equivalence. No phase may convert a missing capability into a passing result. Schema/provisional resolution precedes adapter implementation; supported coverage validation follows it. Enforced early supervision, compatible persisted control and an identified bootstrap package precede full startup. IntegrationReady verifier/results/UI contracts precede the first happy run, whose actual evidence closes live acceptance; they shall not require that run to have passed already. The final candidate follows the eight-case demand review, and its immutable identity controls subsequent matrix/repeat acceptance.

The current compatibility issues remain open until independently resolved: **BLOCK-01** environment-dependent composition, **BLOCK-02** startup/admission readiness, **BLOCK-03** shared UI submission explanations, **BLOCK-04** full historical data/API coverage, and **BLOCK-05** business-clock/service capability. Harness-only solutions are preferred within existing interfaces; inability to satisfy these requirements requires a separate shared-code proposal. This specification does not grant that proposal approval.

Release acceptance requires every mandatory requirement and affected scenario above, all eight final-build happy lifecycles plus the repeat, no unresolved blocker on claimed features, preserved independent originals, verified unchanged accepted development strategy/financial artifacts, and a qualification report accurately distinguishing enabled, exercised, unexercised and blocked behavior. Loss cases are successful when their expected valid lifecycle and financial outcome pass; production performance/returns and unrelated workflows remain outside that claim.

Document completion is not release acceptance. Testing stays stopped and application code stays unchanged until a later explicit implementation instruction.
