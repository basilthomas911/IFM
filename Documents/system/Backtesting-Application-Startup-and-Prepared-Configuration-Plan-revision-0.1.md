# Backtesting API startup and saved preparation — minimal implementation plan

Revision: 0.1 — draft for review. Documentation only; no implementation or performance acceptance is claimed.

## 1. Decision and scope

Backtesting is a persistent application session, not an application installation and startup repeated for every test. Configure and prepare it explicitly once, save that configuration and its prepared data in a persistent backtesting PostgreSQL database, and reuse them until the user explicitly changes them.

When the API server loads in Backtesting mode, load the last saved configuration and prepared data into memory. **Do not run preparation, preparation validation, automatic repair or requalification on startup, on restart, when listing saved tests, or when Run is pressed.** The saved prepared data is the authority for this mode.

This plan changes harness ownership and lifetimes. Use the same C# strategy workflow and immutable snapshot contracts. Do not change strategy rules, calculate replacement research results, modify Development startup, or introduce another strategy engine. Preserve DR1/SB1/V33/V8, research baselines and original failed evidence. Development remains stopped and financial execution disabled during this work.

The initial implementation is the minimum nonfinancial backtesting session with Morning Bull first. Existing financial qualification remains separate; this plan does not replace durable orders, fills or financial recovery with volatile memory. Full-session replay should take minutes rather than simulated market hours; no full-session throughput result has yet been demonstrated by this startup change.

## 2. Verified current implementation

- `TomasAI.IFM.Application.Api.Server/Program.cs` selects run mode before server composition.
- `TomasAI.IFM.Application.Backtesting.Host/Program.cs` already owns a persistent Backtesting HTTP/control host. Extend the existing host composition; do not add a second API server or a parallel control application.
- `BacktestingFrozenInputPreparation.ListAsync` currently calls `QualifyAsync`; `PrepareAsync` also calls it. Listing or running a saved selection therefore still performs input qualification.
- `BacktestingProcessRunEffects.PrepareAsync` prepares runtime metadata and starts/prepares an owned worker for the run. This is a different lifetime from the requested resident session.
- The candidate `IMPreparedContext/PreparedContext.cs` already holds immutable typed inputs and creates independent cursors. `IMWaveRunner` and the IM memory qualification already demonstrate reuse between fresh nonfinancial runs. That is a reusable component, not proof that the API Run button is wired to it.
- SP16's separate command-line feed qualification repeats metadata-host construction, imports 132 prepared history summaries, publishes/assigns configuration, stops that host, and then constructs the feed host. It is not a minimal interactive Run path. The latest attempt reached Assigned but failed before feed admission. Keep that failed evidence unchanged.

## 3. Three lifetimes — keep this distinction visible

| Lifetime | Work | Trigger |
|---|---|---|
| Explicit configuration preparation | Choose strategy/data settings; prepare missing history, calendars, indicator seeds and parameter publications; save completed prepared data | User chooses Create Configuration or explicitly Apply/Prepare Changes |
| Application session | Connect to the persistent backtesting store, load the last saved configuration/bundle, construct reusable runtime services and memory context | API server starts in Backtesting mode |
| Individual run | Create fresh mutable state and replay selected resident inputs through the same C# workflow | User presses Run |

Test-data selection is not another preparation phase. Selecting an already prepared dataset loads its saved records into memory once if they are not resident. A repeat selection is a memory reference lookup. Selecting unprepared data must explain that explicit preparation is needed; it must not silently prepare it on Run.

## 4. Persistent backtesting storage — two small tables

Use one persistent backtesting database, outside every disposable run reset and cleanup. Reuse an existing dedicated backtesting database only if its lifetime already survives API/launcher restart; the current control database name alone does not prove that property. If its launcher deletes/recreates it, separate the preparation store from that disposable lifetime. Do not add a new PostgreSQL process per run.

Minimum logical tables (names provisional):

| Table | Stored content |
|---|---|
| `backtesting_configuration` | Last selected profile, saved revision, compatible payload contract version, strategy/test settings, configured dataset/period choices, prepared-bundle references and save time |
| `backtesting_prepared_data` | Bundle/dataset identity and configuration revision, prepared reference/history facts, calendar/session data, indicator seeds, strategy/operator parameter values and compact replay inputs or prepared snapshot inputs needed by the selected mode |

Use structured data and compact typed/binary payloads as appropriate; do not convert every raw tick into a PostgreSQL row or duplicate all research archives. Preserve original research data. All derived inputs needed for a prepared selection must be persisted, rather than requiring the original preparation pipeline again on restart. A retained external source locator must not cause startup to scan/re-hash its archive; selected source data is loaded at selection time if that mode needs it.

Save configuration and its complete bundle references atomically. An interrupted explicit save leaves the previous completed saved configuration selected. Reuse existing result storage; do not build a new audit/versioning platform for this change. Run results and transient case state must not overwrite prepared rows.

Keep credentials, live connections, tasks, process identities, active replay clocks/cursors and mutable strategy/account state out of saved preparation. Save data values/templates, not executable process state.

## 5. API startup — load, do not prepare

1. Select Backtesting mode and connect to the persistent backtesting database. Required shared services are established once for the application session.
2. Read the last saved configuration and its prepared bundle. Decode it into the existing immutable in-memory context. Default to the last saved test/data selection where practical; load another prepared selection when the user selects it.
3. Construct the reusable workflow/replay runtime and publish Ready to the UI.

No raw-history scan or hashes, history import commands, Guard/H2 recalculation, parameter publication/assignment, catalogue rebuilding, downloads, fixture regeneration or launch of a metadata-preparation child is permitted in this normal startup path. Do not use the previous `ImportAndAssign` path as an implicit prerequisite.

On a first launch with no saved configuration, show Configuration Required and wait for the user's explicit preparation action. Ordinary database reads/deserialization can report missing, unreadable or unsupported saved data; they must not launch a preparation checker, silently migrate prepared values or rebuild anything. Report one concise actionable load error. A compatible software restart loads the saved values unchanged. An incompatible payload contract requires an explicit user configuration update/preparation action.

Database schema installation/migration is a deployment/configuration operation, not history/data preparation repeated on Run.

## 6. Selecting prepared test data

1. Resolve the saved prepared dataset and requested session/wave from the in-memory catalogue.
2. Load its compact persisted records into memory on a cache miss; reuse the resident immutable object on a hit. Publish Data Ready only after loading finishes.

Loading/decode time is visible as selection/load time, separate from replay time. Do not relabel calculations or regeneration as loading. Use a bounded cache for selected inputs rather than loading every research year into RAM. The first implementation needs one active dataset; no general cache framework, preload scheduler or multi-run concurrency is required.

## 7. Run — minimum in-memory path

1. Capture references to the selected immutable configuration and resident dataset; allocate a new run ID, cancellation source, replay clock/cursor, mutable strategy state and result buffer.
2. Advance virtual time directly through the selected records. Do not pace replay using market wall-clock time. Preserve causal ordering and required strategy timer behavior.
3. Generate the configured genuine ITI/price-milestone triggers, capture immutable snapshots, and run the same five C# workflow operators. Snapshot-driven cases supply their prepared snapshots directly. Keep source-derived and supplied-snapshot results labelled separately.
4. Return results/status/chart data. Persist the completed result using the existing result mechanism as a separate measured finalization step; a disk/database write is not advertised as memory-only execution.

No process launch, new database/schema/user, per-run infrastructure reset, archive qualification, preparation, parameter publication/assignment, metadata host, full container graph construction or workflow implementation replacement is permitted between Run and the first evaluation. Reuse the resident runtime with a small fresh case scope. Reset only mutable per-run state; keep prior immutable snapshots/results isolated from the next run.

For the current nonfinancial scope, no broker/emulator/financial host is started. If later enabling financial cases needs persistent event writes or financial owners, expose that as a separate execution profile and measure it separately. Do not claim those paths execute entirely in memory.

## 8. Configuration changes and stopping

- Editing a setting does not alter an active run. Keep the selected saved configuration active until the user explicitly applies changes.
- Explicit Apply/Prepare Changes runs the existing required preparation once for the changed inputs and saves a completed configuration/bundle. Do not rebuild unrelated prepared datasets.
- Stop cancels and joins the active case, releases its mutable state and returns the resident session to Ready. It does not stop shared services, delete the preparation database or rebuild the runtime.
- API shutdown joins active work and releases services/memory. Restart loads the last completed saved preparation. Runtime interruption does not require strategy replay or financial recovery in this nonfinancial profile.

## 9. Minimum implementation sequence

| Task | Minimum deliverable | Completion evidence |
|---|---|---|
| BS01 — locate lifetimes | Map existing API/control/UI Run routes and separate preparation, session and case ownership | Exact source map; no second host/framework |
| BS02 — save preparation once | Add the two persistent logical tables and an explicit prepare/save action; import the existing qualified prepared values instead of recalculating them where available | A completed saved configuration/bundle and atomic-save behavior |
| BS03 — load session | Backtesting API startup loads saved values into a resident immutable context and reusable runtime | Restart loads the same saved revision; preparation call count zero |
| BS04 — select and Run | Route selection to resident/prepared data and Run to a fresh in-memory case using the same workflow | Repeat run reuses context; no preparation, infrastructure creation or file qualification on Run |
| BS05 — concise UI and measurement | Show Load Configuration / Load Data / Ready / Running / Completed or Error; keep appended status messages, existing charts/captions and separate timings | Cold startup, selection, Run-to-first-decision, replay and result-save measurements |

These five tasks refine the remaining startup/feed work; they do not add five SP packages or change accepted IM/V33 evidence. Morning Bull is the first functional case; broader strategy/session expansion follows after the split works.

## 10. Small qualification set

Use focused tests only: save/load, API/session restart using the saved bundle, repeated Run using the same immutable inputs with fresh state, and cancellation returning to Ready. Count preparation calls and infrastructure launches instead of constructing another large qualification matrix. Check that both repeat runs record the expected workflow decisions without shared-state leakage. These checks do not require Development or financial execution.

Record startup and selection cost honestly. The run-only clock begins after Data Ready, as explicitly requested by this lifetime split; preserve a separate application-load-to-ready measurement. Never relabel the earlier failed end-to-end SP16 attempts as passing under the new timing boundary. Retain the existing 120-second per-case ceiling until separately amended, while optimizing actual execution far below it. Full-day minutes is a target to measure on a selected full-session dataset, not a result inferred from a short wave.

## 11. Deliberately excluded from this change

No automatic preparation validation on startup or Run; no startup archive checksum campaign; no background refresh or auto-repair; no new broker/recovery design; no per-run native/application host lifecycle when the minimum profile can reuse a session; no new generic cache/orchestration framework; no Rust engine implementation; no strategy tuning; no claim of feed-integration, financial or full-day performance acceptance from this document.

At revision 0.1 publication, only this plan is authorized by the latest instruction. No application code changes, builds, test execution, infrastructure launches, database creation, Development startup, financial execution, commit or push are part of preparing this document.
