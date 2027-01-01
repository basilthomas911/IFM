# Resident backtesting financial runtime and run contexts

Revision: 1.0, 2026-12-28. Governing correction to the financial startup checkpoint and the per-Run financial allocation model.

## 1. Required behavior

Backtesting is a resident application. Its selected financial actors, service container, broker adapters, connections and immutable prepared configuration are initialized once and remain available. Pressing Run must not construct, restart, reset, re-register or dispose those actors or services. Run selects an execution context and advances prepared data through the same C# strategy, risk, single-actor submission, emulator and independent exit logic.

The database stores configurations, prepared financial starting states, run/group identities, durable financial events and results. A new Run is not a new application, infrastructure installation or configuration deployment. A run group is an identity for related executions and their selected configuration; it does not require a second actor system.

This correction supersedes requirements for fresh actors, service graphs, databases, NATS accounts or credentials on every ordinary resident Run. It does not remove actual order/fill/accounting durability or permit reuse of another Run's mutable financial state. Development behavior and the preserved DR1/SB1/V33/V8 packages are unchanged. Full crash recovery remains deferred; Recovery Pending continues to prevent normal strategy activation where reconciliation is required.

Status: design and implementation requirements, not evidence that the current runtime already behaves this way. The existing financial path still creates a graph per Run. No new financial execution or Development startup is performed by this document.

## 2. Lifetimes

| Lifetime | Contents | Transition |
|---|---|---|
| Application | DI container; the selected financial actor instances and supervisor; stable database pools and NATS connections/subscriptions; broker/emulator service ports; physical-clock asynchronous persistence owners | Start once; stop on application shutdown. An explicitly selected incompatible package/infrastructure change may require an application restart. |
| Saved configuration revision | Strategy/catalog/risk/broker/cost settings; prepared session inputs; typed execution bindings; immutable initial financial state | Load once from the existing backtesting store. Explicit changes save a new revision and prepare only affected inputs. Selection of resident data is a reference lookup. |
| Run group | Selected configuration reference, case selections, account-state mode and child Run/result references | Save/load with the existing backtesting configuration and result contracts; no new resource provisioning or generic scheduling framework. |
| Run | Identity; source epoch/cursor; virtual clock and timer state; strategy state; emulator account/order/position state; cash/reservations/grant state; execution/protection state; financial cache; result collection | Select a small typed context initialized from the prepared starting state, then execute. Completion retires run ownership, not application actors. |
| Original financial operation | Pending submission/fill/close identity, captured Run context, durable records and outstanding callbacks | Remains associated with its original Run until normal financial closure. Changing UI selection never redirects it. |

Fresh state means selecting an isolated state context. It does not mean resetting resident actors, rebuilding their dependencies or replaying setup commands. Only genuinely mutable account/strategy/source data is different between independent simulations. Immutable input/configuration objects are shared by reference.

## 3. Startup and explicit configuration

1. Start the required actor/service population and infrastructure connections once in Backtesting mode. This step is independent of the first Run identity and must not issue a trade.
2. Read the last saved configuration, prepared inputs and initial financial state from the existing backtesting database. No archive scan, publisher run, history rebuild, schema installation or preparation campaign is hidden in loading.
3. Resolve reusable typed financial policies, execution definitions, broker/cost rules and routing at startup or explicit configuration selection. Keep those references resident.
4. Publish Ready when startup and the selected saved context are available. Financial execution remains subject to its existing explicit release/admission requirements. A missing saved dependency produces an actionable status and explicit Prepare action, not an automatic repair or repeated Run-time bootstrap.

Initial installation and explicit Prepare may perform required database/schema work and establish the starting financial configuration. Application restart loads the saved result. Initial-capital state is a prepared starting-state reference, not an instruction to submit the same funding/configuration commands for every independent simulation. The financial event/read model must identify that starting-state reference so opening capital plus a Run's durable changes can be reconstructed without copying an entire database.

## 4. What Run does

1. Select the already resident configuration and prepared session. Admit one active replay using existing control ownership.
2. Allocate a Run identity and select its typed state context. Independent comparisons use the saved initial account state. Carry-forward/compounded account state is used only when explicitly selected in the group configuration; it is never inferred from whichever Run finished last. The initial implementation retains independent Runs as the existing default.
3. Dispatch prepared records in memory through the same C# workflow. Resident actors resolve explicitly scoped state; they are not reconstructed. Ordinary observations do not serialize/hash snapshots, query SQL or republish configuration.
4. Existing risk/submission/emulator/exit processing records genuine material changes asynchronously under the original Run identity. Run-specific ownership/grant identifiers may differ; their creation must not trigger a new global deployment, actor startup or full financial configuration readback. Required grant/order transitions remain durable.
5. After actual pending orders, positions, reservations, closes and source ownership are resolved, mark financial completion. Results and independent audit status remain separate. Release the Run context when its owners no longer reference it; keep the resident actor system and infrastructure running.

The warm Run path has zero calls to WebApplication/DI graph construction, service registration, ActorRuntimeStartup, actor reset/shutdown, database cloning, NATS account creation/HUP, configuration publication, immutable catalogue rereads, baseline funding or process launch. No initialization is moved into the first price tick to disguise its cost.

## 5. Run-aware state and asynchronous work

Resident financial services must receive a Run context explicitly or through an owning envelope resolved at the dispatch boundary. The exact context is captured for broker requests, financial commands, timers, audit items and callbacks. Do not use a mutable global 'current Run' to route an outstanding operation. Ambient thread state alone is insufficient for callbacks arriving on broker/NATS/background threads.

The following data must be scoped rather than stored as one application-wide mutable account: emulator ledger/orders/quotes, scenario/fault state, execution plan and standing grant, replay clock/scheduler/causal work, financial authority/cash/decision caches, source cursor, position/protection state and audit/result counters. Actor instances may hold references to the context resolver and immutable services; they must not retain a first-Run concrete context as a singleton dependency.

Durable storage/read-model access and cached aggregates require the same Run/account identity. Reusing portfolio/fund integer IDs without a Run partition is insufficient. Existing tables/stream contracts must be reviewed before choosing the smallest compatible discriminator. Use the dedicated backtesting database with Run-aware streams/read models; keep preparation/configuration shared. No per-Run database/server/account provisioning is required. Reuse existing preparation/result storage where possible; do not introduce a second configuration store or per-tick table.

Late callbacks update their original context or report an explicit stale/unresolvable ownership fault; they never update a successor Run. Original financial contexts stay retained while material work remains. Audit may finish asynchronously after financial completion using its captured Run identity and physical-clock storage. Completing audit must not dispose shared services. Physical network/storage watchdogs remain independent of virtual replay time.

## 6. Verified compatibility work in the current code

| Current path | Current lifetime coupling | Required replacement |
|---|---|---|
| `Host/BacktestingResidentFinancialStartup.cs` | Loads/prepares a stopped database seed, then delegates every Run to a fresh graph creator | Own one resident runtime; load selected saved configuration/starting-state references once. |
| `Worker/Trading/BacktestingPreparedRamNormalGraphCreator.cs`, `BacktestingNormalFinancialGraph.cs` | Constructs WebApplication/DI, binds concrete Run clock/source/services and starts actors for every Run | Construct composition at application startup; Run receives only a context lease. Existing isolated qualification helper remains explicitly separate until retired. |
| `Host/BacktestingResidentFinancialResources.Prepare.cs` | Clones a database, adds credentials/NATS account and HUPs the server per Run | Establish application resources once; persist run/group records in the existing database and reuse application connections. |
| `Worker/Trading/BacktestingPreparedRamNormalGraphCreator.Services.cs` | Registers concrete Run scheduler, replay binding, emulator/observation objects and metadata policy as singletons | Register stable context-aware ports once; state belongs to the captured Run context. |
| `Core/Startup/ParameterSets/EsDailyReplayExecutionBinding.cs` | Constructor fixes Run/account/clock and one-shot plan/source binding | Keep per-Run binding data immutable inside its context; resident callers resolve the exact context. Do not simply remove one-shot guards or mutate an old binding. |
| `Framework.TradeBroker.InteractiveBrokers.Emulator/Engine/EmulatorLedger.cs` | One concrete mutable ledger contains account/order/position dictionaries | Resident emulator service routes to Run/account state; independent simulations share policy/code, not ledger mutations. |
| `Worker/Trading/BacktestingPreparedRamNormalGraphCreator.Readback.cs` | Rereads definitions/publication, prepares grant/runtime and loads cache per graph | Share loaded immutable definitions; scope actual ownership transitions and mutable cache values without full reconfiguration. |
| `Worker/Trading/BacktestingResidentFinancialScope.cs`, creator `Allocation.DisposeAsync` | Run/audit cleanup disposes the graph, NATS and scheduler | Dispose run-owned state only after its joins. Application shutdown owns shared actor/connection disposal. |

These are implementation dependencies, not reasons to retain per-Run startup. Sharing the existing one-shot graph unchanged is unsafe because it would reuse captured state. A graph pool or prestarting a replacement graph after every Run also fails this requirement: it merely hides repeated initialization.

## 7. Minimum implementation sequence

1. Separate application-owned runtime and Run-owned state at the existing Host/factory boundary. Establish actor/connection lifetime once; keep nonfinancial resident execution unchanged.
2. Replace concrete first-Run singleton captures with explicit Run-aware financial/emulator/source/cache ports. Preserve the existing financial policies and algorithms. Resolve context once per dispatched operation and retain typed references for its hot-path work, rather than querying a registry for every field.
3. Use the existing backtesting database for initial-state references, Run/group partitions, financial events and read models. Remove ordinary Run resource provisioning and immutable configuration republishing only after scoped readers/writers and caches use the same identity.
4. Change completion/audit cleanup to release Run ownership while retaining shared actors/services. Integrate status/UI with the existing result and audit fields; do not add duplicate consoles/charts.
5. Qualify one Morning Bull profit, repeat profit with the same resident actors, then loss and No Trade. Reuse existing strategy/financial evidence for unchanged algorithms. Expand to the remaining existing strategy cases after the resident lifetime is proved; no research rerun or new crash-recovery framework is required.

Do not add a parallel financial simulator or weaken the normal risk, quantity/partial-close accounting, independent exit, late-fill or durable handoff checks. Implementation can update the candidate infrastructure needed to expose context ownership; Development activation and preserved packages remain separate.

## 8. Focused acceptance and timing

- Within one application process, profit/repeat/loss/No Trade use the same DI container, actor supervisor, exact actor object instances, broker service ports and application connection owners. Actor-construction/start counts remain unchanged after Ready. Record this identity evidence once at each Run boundary, not per market row.
- Warm Run repeats perform zero schema/seed/configuration preparation, database clone, NATS reconfiguration, actor/container construction, immutable configuration SQL reload or shutdown. Assert these counts with focused seams; a fast elapsed time alone is not proof.
- Independent profit repeats have different Run identities but equal normalized business results and the same starting capital. Loss and No Trade show no cash/order/reservation/fault/quote/timer leakage. No Trade submits no orders. State initialization is measured separately from replay.
- An original Run's delayed fill/close/audit callback cannot modify the next Run. Existing pending/open/recovery ownership prevents unsafe entry or state release. Independent exits continue when UI strategy admission stops. No strategy replay is introduced.
- Financial postings/read models remain reconstructible from the prepared initial-state reference and actual Run events. Preserve balanced postings, actual fees/slippage, quantity-aware partial reductions, flatness, zero pending capacity and truthful financial/audit status.
- Measure application startup, selected-data load, context selection, first decision, replay, material completion and audit separately. Record startup/actor-start counts and allocations with timings. Retain the existing 120-second bounded-case ceiling, aim to make warm context selection negligible, and report actual measured performance rather than inventing a new latency guarantee.
- Retain configured memory bounds. Release completed contexts independently of resident services; audit retention stays bounded. Do not retain all raw ticks/results/ledgers from every historical Run in RAM indefinitely; persist results and retain only the configured working window.

The earlier 8.440s/21.495s financial-completion evidence remains valid only for the prior per-Run graph implementation. It does not qualify this resident-runtime design or a full-morning runtime. Current scoped evidence remains in `D:/IFM/Backtesting/SnapshotApplicationAcceptance/3a57351236e0/compact-audit-v1`.
