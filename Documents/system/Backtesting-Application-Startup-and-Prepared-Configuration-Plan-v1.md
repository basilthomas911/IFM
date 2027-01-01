# Backtesting API startup, reusable date-range configuration and strategy editor

**Current resident delivery scope — Backtesting qualified:** **6/6 scoped gates passed (100%)** with the unchanged R24 managed/financial core, UI-only successor, thirteen persisted prepared configurations and actual native full-RTH repeat/15:45 closure/32controls/Save/readback/normal-stop proof. [final scoped acceptance](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/strategy-router-r21-implementation/backtesting-acceptance-reconciliation-r24-v1/final-backtesting-scoped-acceptance-v1.json) defines evidence and scope. Preparation remains explicit and Run uses resident inputs. Development stays stopped; full crash recovery and legacy removal remain deferred.

Revision:0.9 — final Backtesting qualification reconciliation. This closes the scoped Backtesting readiness/use/withdrawal evidence; it does not activate Development or complete both-mode delivery.

Revision: 0.9 — R24 acceptance evidence reconciliation, no architecture or permission change. Integration package acceptance remains 1/8 (IN00 build-only); 12/12 is the case suite. Initial full-RTH/15:45 evidence is achieved, while whole application and Development acceptance remain pending.

Revision 0.3 is preserved in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.3.md), SHA-256 `610859e96d49a1f06e97bb52b41a5180e6eb2d433de671115064ba79786d5967`.

Revision 0.2 is preserved in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.2.md), SHA-256 `10fde71466a98ae8b13a06961ff93b0d430384e6ff814f34b4f4e875107f91b2`.

Revision 0.1 is preserved in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.1.md), SHA-256 `c89cec4af19fa50d0045628567abac76f1a0b6a0f9c747c67579a273314979e7`.


Revision 0.4 is preserved byte-for-byte in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.4.md), SHA-256 `dfb68156682bcbb68ba60e318fe7ccb8209a3d0d1c566935cd9227c4fab0e4cc`.

Revision 0.5 is preserved byte-for-byte in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.5.md), SHA-256 `d591e50cf69ff732eadc0579487dc858876c6c00616ae0084ecf79d3ccfa6cdc`.

Revision 0.6 is preserved byte-for-byte in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.6.md), SHA-256 `78f2d0ad3341ff1cf4cb7a24434f9cc61080ab400364b24f2f536a886de7b95f`.

**Current integration authority:** [Implementation revision 2.9](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#revision-29--required-application-integration-and-completion-gates), IN00–IN07, and [in-memory bridge design revision 2.9](ES-Daily-InMemory-Financial-Bridge-Design-v1.md). Section 17 governs the corrected source/financial boundary and supersedes conflicting older bridge assumptions. These are the remaining required Development and backtesting UI delivery steps; they do not replace or restart completed BS work. Implementation, qualification and activation are separate. This update is documentation only: no code/configuration/schema changes, builds, tests, services, financial execution or Development startup are authorized. Preserve DR1/SB1/V33/original V8 and current IFM data.


Revision 0.7 is preserved byte-for-byte in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.7.md), SHA-256 `aa4a27d5cd081a9c39a5aa9f5167215d060b09a85dfc1000721b8a83551d012e`.

## 1. Governing rules

- Configure the selected date range once, explicitly prepare its required strategy data, and save it in the persistent backtesting database. Reuse that saved configuration whenever the same range and saved settings are selected.
- There is one default Morning Bull execution route through the existing C# workflow. Do not introduce competing Morning Bull routes. The saved configuration supports all four strategies; Morning Bull is the default run selection and first implementation proof.
- All strategy windows and date-dependent inputs come from the saved strategy-backtest configuration. Do not substitute hardcoded windows, today's market state or a live feed.
- API startup/restart loads saved values into memory. **No preparation checking, requalification, archive hashing, history import, recalculation, publication, repair or regeneration occurs automatically.** Run and listing/selecting saved configurations must not trigger preparation.
- The entire nonfinancial replay runs in memory, not only the interval before its first decision. Persist results after replay as a separate operation.
- Preserve DR1/SB1/V33/V8, original research and failed evidence. Keep Development and financial execution stopped. No strategy-rule changes, Rust implementation or financial-recovery redesign belong to this plan.

## 2. One saved configuration per selected date range

A saved profile identifies the selected start/end dates and data source, saved settings revision, and its completed prepared bundle. It contains shared date/session inputs plus per-strategy settings for:

1. Morning Bull — default selection.
2. Morning Bear.
3. Afternoon Bull Fade.
4. Afternoon Bear Extension.

Each strategy has its configured evaluation window, replay coverage, timezone/session interpretation and existing strategy parameters. Preparation resolves those settings for each actual session in the range, including applicable contracts, calendar/short-session times and causally available history/indicator inputs. Shared history is prepared once for the range, not once per strategy or test.

Selecting any already covered strategy or subset of strategies reuses the same prepared configuration. Enabling a covered strategy is a run selection, not a reason to prepare again. Do not silently reuse old settings merely because dates match; select the saved revision the user chose. Changes use the explicit actions and affected-data rules below. Overlapping-range merging and generic caching are unnecessary in the first implementation.

**Initial Run unit: one selected trading session within the saved date range**, with one or more already covered strategies selected for that session. The range's configuration and per-session preparation stay persisted and reusable. Load only that session's replay records and required prepared context into memory before Run; prior history may cover earlier dates but cannot expose future session data. A wave fixture remains a bounded single-session test. Run does not silently process the whole date range. Multi-session batch scheduling is deferred and does not require redesigning the saved range configuration.

## 3. Preparation/data lifetimes and financial ownership

| When | Minimum work |
|---|---|
| Explicit Create / Apply and Prepare | Calculate missing preparation once; save a completed configuration and bundle atomically. Import existing qualified prepared values where available. |
| API starts or a saved range/session is selected | Load the saved range configuration and catalogue, then the selected session's persisted inputs into one resident immutable context; establish reusable services once. |
| Run is pressed | Create fresh mutable state, advance virtual time through resident records, evaluate the same C# workflow and collect results in memory. |

Financial execution additionally follows implementation revision 2.6 and section 17: reusable infrastructure and selected immutable context are separate from fresh backtesting run scopes and retained material financial owners. Development uses its actual continuing account/clock and is never reset as a fresh backtest. New Run admission waits for prior ownership to close or reports FinancialClosurePending. Material callbacks remain owned by their original run.

Loading is reading/decoding saved data. It must not hide preparation, publication or source qualification. A repeat selection of the resident range/session is a reference lookup. One resident session and one active run are sufficient. Preparation and saved-data loading remain separate implementation operations; a load failure never invokes preparation.

## 4. Concrete persistent store and saved payload

Use the existing dedicated Backtesting PostgreSQL service: database `ifm_backtest_control` in container `ifm-backtest-postgres`, on named volume `ifm-backtest-postgres-data`. Store preparation in a distinct `backtesting_setup` schema. This is the selected implementation target, not a claim that preparation tables already exist or that live infrastructure has been inspected.

The existing infrastructure script declares that volume and creates the control database only if absent. Existing per-run resources use separate case databases. Extend those existing lifetimes: normal launcher/API shutdown and Run/Stop/reset/retirement must preserve the preparation schema, control database, named volume and persistent infrastructure identity/credentials. Do not use the disposable SP16 component directories/databases. Do not add a PostgreSQL server per case or require Scylla/NATS merely to store prepared inputs.

Use at most two logical tables; reuse suitable existing storage instead of duplicating it:

| Logical table | Minimum content |
|---|---|
| `backtesting_configuration` | Profile/date range, saved revision, payload contract version, source/strategy settings, completed bundle reference and selected-profile pointer |
| `backtesting_prepared_data` | The immutable bundle or compact per-session payloads belonging to that saved revision |

The bundle contract must explicitly represent: session dates and calendars; contract/instrument references; prior-history/Guard/H2 facts needed by configured strategies; indicator seeds and timestamped publications; existing parameter/publication values; per-strategy bindings/windows; compact replay records with event/receive/availability time and original sequence; and the initial-state seed needed for a fresh run. Include existing configured test/fault inputs where applicable. Preserve missing/unavailable fields honestly.

Persist data values/templates, not live services, credentials, tasks, replay clocks, case IDs, mutable detector/strategy state or account positions. The database payload must bind directly to the existing typed prepared runner inputs; do not run the configuration publisher to manufacture a new run-scoped bundle on startup or Run.

An explicit prepare/save operation validates/prepares only its affected inputs once and publishes the completed configuration plus bundle references atomically. Unchanged prepared session payloads can be referenced by the new saved revision without copying or recalculating them. Failure leaves the previous completed configuration selected. Run results cannot modify prepared rows. Preserve original research archives; save compact prepared records rather than one database row per raw tick or copies of entire research archives. A selected session must not depend on re-reading its original archive during Run.

Use the following small change-impact table, owned by the same backend configuration contract; do not build a general dependency engine:

| User action | Save/preparation behavior |
|---|---|
| Choose an already prepared session or covered strategy subset | Select/load only; no preparation or new prepared bundle |
| Rename a profile or change a remembered/default selection | Save metadata only when requested; no history calculation, source qualification or bundle replacement |
| Apply values identical to the saved values | No-op; reuse the existing saved revision and bundle |
| Change a supported strategy parameter/window within available data coverage | Explicitly save the changed configuration/bindings; reuse existing history and seeds unless that field's declared dependency requires a derived-data update |
| Extend dates/coverage or change a source/indicator dependency | Explicit Apply and Prepare computes only missing/affected sessions and derived inputs; retain unaffected prepared data |

The backend reports any preparation needed only when the user edits/applies a change. It must not perform this dependency check by requalifying saved data at startup, selection or Run.

Database schema installation is an explicit installation/update operation. Normal startup only reads saved rows. Missing/unreadable/unsupported payloads produce one actionable load error without automatic checking, migration or rebuilding of prepared data.

## 5. Exact application and execution route

Extend the existing persistent `TomasAI.IFM.Application.Backtesting.Host` API/control host used by the Backtesting launcher and UI. Keep a single server session; do not start a second API server per case. Reuse the candidate `IMPreparedContext` / `IMWaveRunner` composition and the normal C# strategy workflow/policies as the minimum resident execution path.

For this nonfinancial profile, route **Run, Stop, current status and current results/charts** through the resident session using the existing API/UI surface. Replacing worker preparation alone is insufficient: this profile must bypass the legacy `BacktestingRunCoordinator` durable control gateway and worker discovery/receipt-file reads in `BacktestingControlOutput`, as well as `BacktestingProcessRunEffects.ResetAsync` / `PrepareAsync`, `PrepareRuntimeMetadataAsync` and per-run worker preparation. Run acceptance, active-run state, cancellation and status/results are held in the resident session, not written to the old durable control pipeline during replay. Do not create a second API server or a new orchestration framework.

The saved configuration and prepared-input database is used before Run; result persistence is used after replay. The nonfinancial resident path must not invoke a legacy background reconciliation/polling path that performs database/messaging/file work for its active run. Keep the old financial/component qualification paths separate and unchanged; do not remove their safeguards or relabel their evidence. BS01 must identify the exact dispatch boundary that selects the resident profile and ensure all four control/output operations use it.

The existing IM loader is short-wave/SyntheticControlled-specific, and `PreparedWave` currently decodes MBP10 records and bounds its source to 4,096 records. It is not already a genuine full-session Trades loader. BS01/BS02 must provide the small typed-data adapter required for the saved bundle, reusing the existing `ResearchCorpusRunner` historical session reader/generator and prior-history inputs where appropriate. Keep its existing calculation ownership; do not invent a second strategy calculator, fabricate quotes, relabel synthetic input as authentic, or simply remove row/byte limits. Preparation-time source decoding/qualification stays in explicit preparation.

Native-process feed qualification and a separate supplied-snapshot execution mode are deferred from this minimum startup delivery. They must not be hidden prerequisites of the one default Morning Bull route.

## 6. Startup, selection and the complete Run boundary

**Startup:** select Backtesting mode; connect to the persistent store; load the last completed saved range configuration/catalogue and last selected session's inputs; construct reusable services; display Ready/Data Ready once that session is resident. Do not load all sessions in the range into RAM. With no saved profile, display Configuration Required and wait for explicit configuration.

**Selection:** select a saved date range, then one session and a covered strategy subset; load that session's persisted records once if not resident; display Data Ready. An unprepared range/session asks for explicit preparation. Listing/selecting saved ranges performs no source qualification. API restart restores the last completed selection without regenerating data.

**Run:**

1. Capture the selected immutable configuration/data references and create fresh case-local state.
2. Advance the virtual clock directly through recorded availability/sequence order. Generate ITI/price-milestone triggers through the selected existing calculation path, capture immutable snapshots and evaluate the same five C# operators.
3. Collect snapshots, decisions, appended status messages, chart updates and result summaries in bounded memory. The existing UI/control output endpoints read this active in-memory run view, tagged with its run ID and saved configuration revision, rather than stale database projections. UI delivery is batched and cannot pace the replay at market wall-clock speed. Keep existing chart captions; genuinely unavailable data remains unavailable.
4. Finish or stop replay and return the available results. Save completed/partial results using the existing result mechanism in a separately measured finalization step. Keep **execution outcome (Completed / Cancelled / Failed)** independent of **save status (Saved / Not saved)**. On a save failure, preserve the actual outcome and reason: show Completed — results not saved, Cancelled — partial results not saved, or Failed — partial results not saved as appropriate. Retain the bounded in-memory result and offer explicit Retry Save. Retrying save must not repeat strategy evaluation or preparation, change the execution outcome, or create a second result identity. Use the original run/result identity with the existing result store.

From Run acceptance through replay completion there are **no database queries/writes, file/archive reads or hashing, NATS-dependent strategy exchanges, preparation, history commands, parameter publication/assignment, new processes or full host/container construction**. Use the existing in-memory workflow/audit sinks. This does not remove strategy decisions, causal ordering, cancellation or genuine timer behavior. Shared policy/services are resident; small mutable workflow/dispatcher instances may be case-local.

No broker, emulator, financial host or live feed is started by this profile. Future durable financial execution is a separate profile and is not advertised as memory-only.

The existing completed/partial result remains available in the same in-memory view after replay. Never present an older persisted run as the current result. Because this profile is nonfinancial and memory-only during replay, API process termination can lose unsaved output; do not add automatic replay or a new recovery service. Keep at most the bounded active/latest result. Before replacing a result whose save failed, require an explicit Retry Save or Discard; do not silently lose it or accumulate an unbounded history in RAM.

## 7. Fresh state, memory and editing rules

Every Run receives a fresh run/evaluation identity, source epoch, availability cursor, virtual clock/timer queue, detector/wave state initialized from the saved seed, selection/capacity scratch state, cancellation source and output buffers. Do not carry previous extremes, position state, decisions or pending callbacks into the next run. A whole day's data may be resident, but operators see only inputs available at the current simulated cut.

One active run is allowed. Apply/Prepare and resident-session replacement happen only when idle; editing draft fields does not change a running or selected saved configuration. Run selection, editor drafts and the completed saved configuration are distinct values, not separate services. Stop cancels and joins the case, releases mutable execution state, retains any bounded partial result and returns to Ready only after that join. An unjoined/faulted case leaves the session unavailable with an explanation, without automatic rebuild or strategy replay. Application shutdown joins active work and releases the session; the preparation database remains intact.

Bound both the active input context and accumulated results. Persist the supported byte/row limits in the configuration contract; initially retain the existing approved short-case strategy/replay memory scope. BS02 must account for compact full-session records and result growth before claiming full-day support. Reject an oversized selection before Run with an explicit configuration action. If the declared result-memory limit is reached during replay, stop and join the case with **Failed — result memory limit reached**, retaining only the bounded partial results already collected. This is a technical failure, not an explained business No Trade or successful completion. Never silently drop rows/decisions, spill replay to disk, disable limits, restart or replay automatically. Saving or retrying the partial result preserves that failed outcome. No multi-dataset cache, background preload scheduler or new memory-management framework is required.

## 8. Implementation sequence and follow-on editor

| Step | Deliverable | Minimum completion evidence |
|---|---|---|
| BS01 — fix ownership and bindings | Map Run/Stop/status/results to the resident session, bypass legacy durable coordinator and worker-file output dependencies for this profile; define runner/data bindings, one-session Run and case-local state | Exact four-operation dispatch/source map and field consumers; no parallel host or strategy implementation |
| BS02 — save date-range preparation | Add/reuse persistent storage and explicit prepare/save with the small change-impact table; persist shared plus configured per-strategy inputs | Atomic save; unchanged data reused; metadata/no-op edits cause no preparation |
| BS03 — load the resident session | Separate load-only operations from preparation; load the saved range catalogue plus one session and construct reusable services | Restart restores the saved selection; preparation/qualification/publication calls are zero |
| BS04 — run entirely in memory | Connect Run/Stop/status/results to fresh case-local replay and a bounded in-memory result view, with no legacy durable run reconciliation | Repeat Morning Bull run reuses inputs and records five decisions per evaluation; no active-run database/file/NATS dependencies; result-limit exhaustion stops with a technical failure |
| BS05 — minimum UI and measurements | Retain controls/charts/captions and appended status; show load/replay/save phases and independent execution outcome/save status | Restart/repeat/Stop coverage; current-run UI output; failed-save retry preserves Completed/Cancelled/Failed and never replays; separate timings |
| **BS06 — four-strategy backtest configuration editor (follow-on)** | **After BS01–BS05, add the editor below using the same backend contract, change-impact rules and preparation actions** | **Four-strategy field binding and save/reopen coverage; selecting covered strategies causes no preparation; unsupported fields cannot appear editable** |

BS01–BS05 must define backend settings for all four strategies so BS06 is a UI addition, not a replacement data model. Functional proof starts with the single Morning Bull route. BS06 does not create four engines, add broker execution, or imply that all four full-session cases have passed. These are six local steps, not six new SP packages; accepted IM/V33 evidence is unchanged.

### BS06 — required strategy backtest configuration editor

Reuse the existing Backtesting screen and consolidate the earlier Harness Case Editor TODO where appropriate; do not build a second editor application.

Minimum fields and actions:

- A saved date-range profile selector, profile name, start/end dates, data source, session timezone and replay coverage. Select one prepared session within that range for Run; remember the last selection as metadata.
- A section for each of Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension. Show enabled/default run selections, configured strategy time windows, and the existing editable strategy/test parameters supported by the shared backend contract. Defaults come from that contract, not duplicate UI formulas or hardcoded strategy windows.
- Shared preparation settings once per range, with per-strategy settings kept in the same saved configuration. Show the saved revision and covered/prepared dates/strategies from stored metadata, without live qualification checks.
- **Create / Edit Draft**, **Apply Changes**, **Apply and Prepare** when affected data requires preparation, and **Discard Draft**. The backend change-impact rules decide which explicit apply action is needed, without source scanning. Metadata/no-op edits never start preparation. Successful save atomically selects the completed configuration; failure preserves the previous selection.
- Selecting a saved range or toggling which already covered strategies to run only loads/selects saved data. It does not call Prepare. Run is available after the chosen saved data is resident.
- Explain unprepared coverage, unsaved edits or unsupported saved data concisely. Do not silently prepare, save/apply edits on Run, or replace missing fields with invented defaults.

The editor and existing run/status/results views use the same resident profile and display execution outcome separately from save status. Save failure never relabels a cancelled or failed test as Completed. Do not add an editor-specific coordinator, worker endpoint or result-saving/recovery service.

Before a field becomes editable, BS01/BS02 must record its backend field name/type, units, existing default, supported values/range, exact consuming C# policy/reader, and preparation impact. BS06 renders that same contract for all four strategy sections; it must not invent a separate UI model or duplicate validation/strategy formulas. A value may round-trip through storage yet be ignored by the runner, so persistence alone is not acceptance. Unsupported/unbound values are displayed read-only with an explanation until an actual binding exists. Window edits must reach the existing workflow's configured session inputs; saving a different clock label is insufficient.

Advanced parameter searches, optimization dashboards, new fault designers, overlapping-range merging and additional execution modes are outside BS06. Existing supported saved fault/test settings may be exposed without another framework.

## 9. Qualification and performance — keep it small

Use the existing expected Morning Bull decisions and a small focused set: atomic save/load; API/session restart with no preparation; two identical single-session runs with independent state and the same immutable inputs; cancellation/join; metadata/no-op edits with zero preparation; one affected-data edit with explicit preparation; and result-save failure/retry without replay. Verify the resident Run/Stop/status/results dispatch never enters the old durable coordinator or worker discovery/file path. Exercise result-limit failure and save-status mapping with small focused fixtures, reusing the same output/save logic for Completed, Cancelled and Failed; this is not another lifecycle campaign. BS06 adds a small field-to-consumer binding and save/reopen check for each strategy plus covered-strategy selection through the same API. Reuse the same fixtures; do not add a new qualification matrix or repeat financial lifecycles for an editor binding.

Measure cold startup, selected-data load, Run-to-first-decision, complete replay and result save separately. The run clock starts at Run acceptance after Data Ready; loading cannot be hidden in replay or preparation disguised as loading. Preserve previous failed SP16 attempts under their original end-to-end clocks. Keep the existing 120-second ceiling for the initial bounded Morning Bull case; it is a ceiling, not a target. A 9:30–16:00 session should run in minutes, without wall-clock pacing, but requires its own selected full-day measurement and explicit supported memory/time budget before acceptance. A short-wave pass is not full-day throughput proof.

## 10. Revision 0.4 review closure and authorization

Revision 0.2's six closures and revision 0.3's four clarifications remain in force. This revision closes both remaining points: (1) Run, Stop, status and results use the resident session rather than legacy durable coordinator/worker-file paths; and (2) execution outcome and save status are independent, including cancelled/failed partial results and a technical failure on result-memory exhaustion. Explicit preparation, saved date-range reuse, one-session memory-only replay and the four-strategy editor remain unchanged. BS01–BS06 are still the complete local sequence; no work package or separate service is added.

This revision authorizes documentation only. No application/harness/native code edits, builds, tests, database changes, infrastructure launches, Development startup, financial execution, commit, push or baseline changes were performed or are authorized by writing this plan.

## 11. Historical status — Implementation status — historical resident Morning Bull

BS01–BS06 are complete. SP16 is accepted for the nonfinancial historical resident source path; the historical strategy-snapshot plan then stood at **17/20 packages (85%)**. The original documentation-only authorization in section 10 records that revision's creation, not a restriction on the user's later implementation instructions.

Explicit preparation computes the original causal prefix once and persists an immutable source-only seed, compact raw-trade rows, causal cohort publications and existing history/policies/calendar. Payload v2 supports this source profile within the original 64 MiB input bound; v1 remains compatible and keeps its 4,096-row cap. Startup loads stored data and builds resident typed indexes; it does not reimport, recompute or requalify source archives. Each Run restores fresh private source state and uses the same C# workflow in memory, with no per-signal serialization/content hashing and no active preparation/store/datasource access.

The genuine 09:30–11:00 proof processes 114,371 original trades into 303 trigger groups and 6,060 operator decisions per fresh Run. Two runs reproduce the full-source business/reference digest. Actual cancellation and fresh restart also pass. Model declarations are hashed once during cold binding, outside the source/evaluation loop. Result export is a separate bounded action; a full legacy export may exceed the unchanged 16 MiB limit and is not silently expanded. The installed qualification configuration covers Morning Bull only, while each trigger still captures all four peer snapshots.

Evidence: [SP16 acceptance](D:/IFM/Backtesting/SP16-Closure-v1/acceptance-v1.json) and [actual resident report](D:/IFM/Backtesting/SP16-Closure-v1/resident-provenance-qualification-report-v2.md). This proof uses saved JSON through the prepared-store interface and actual host/controller delegates in process. It does not claim a running HTTP listener, PostgreSQL wire roundtrip, native-process/live feed publication, VX/Market Outlook coverage or financial execution. Those limits do not become artificial Ready data or successful trade claims.

Development and financial execution stay stopped. DR1/SB1/V33/V8 are preserved. SP17 UI/query integration, SP18 broader performance/storage qualification and SP19 final compatibility/migration/rollback/rollout remain separate.

## 12. Historical status — Scoped C# baseline completion through SP19

BS01–BS06 and the declared historical resident SP16–SP19 scope are complete. Explicit preparation persists date-range inputs/configuration; startup loads the saved revision and Run consumes resident typed inputs with fresh state. Final UI/query qualification retains original times and five decisions, appended status, explicit missing coverage and separate historical financial receipts. Save is explicitly requested after completion; failure/retry/discard does not rerun strategy. The 16 MiB legacy export bound remains unchanged.

The genuine prepared Morning Bull 09:30–11:00 replay runs in approximately 1.18 seconds. This is not cold API startup or a financial lifecycle. The optimized nonfinancial runner and frozen V33 eight-lifecycle financial fallback remain distinct. No full deployed API/UI startup, live/native feed, all-four/full-day resident coverage or new financial-package qualification is claimed. The immutable Harness Case Editor remains a future TODO, separate from the completed four-strategy configuration editor.

[Final scoped dossier](D:/IFM/Backtesting/SP19-Dossier-v1/README.md). DR1/SB1/V33/V8 remain frozen. Development and financial execution remain stopped. No commit, push or rollout accompanies this completion.


## 13. Historical separate typed financial profile qualification

The historical qualification-era snapshot financial bridge was independently qualified for all eight controlled profit/loss cases using the same typed C# workflow, normal risk, single actor and emulator. Reused prepared inputs and fresh isolated financial state pass in 86.7–115.3 seconds per full invocation, including financial infrastructure and durable shutdown. [Accepted qualification](D:/IFM/Backtesting/TypedFinancialBridge-v1/final-qualification-v8-v1/README.md).

This financial qualification is separate from the resident nonfinancial Run timing and default startup profile above. Preparation remains explicit, resident inputs remain reusable, and the existing default does not silently activate financial execution. Development remains stopped; DR1/SB1/V33/original V8, research data and existing IFM data are preserved. Complete Development/live-feed/financial-UI cutover retains its own scope.


## 14. Required application integration — revised by 0.8

The parent plan revision 2.6 retains the full end goal: the typed C# strategy and normal single actor working in Development and backtesting through their respective UIs. Eight isolated financial lifecycle passes do not enable the resident financial Run or prove deployed UI/startup. Existing historical-only financial display remains labelled until current-run receipt wiring is qualified.

- IN00 accepts compatible baseline sources/build/dependencies and provisional targets, without requiring IN01/IN04 runtime wiring. Later gates verify actual bindings; IN06 accepts the final consumed package. Baselines are not overwritten.
- IN01 adds the host-owned financial profile: reusable infrastructure/connections and prepared input context at startup, fresh isolated strategy/financial ownership at Run. Material financial persistence remains required outside the calculation. Do not launch a full process stack or reprepare history per wave.
- IN02 wires saved four-strategy configuration and actual current-run decisions, submissions, fills, positions, PnL and reconciliation to the API/UI. Preserve every actually processed operator decision/explanation through the terminal outcome, source DateTime, appended console and genuine ES/VX/Outlook coverage. RiskApproved does not substitute for a submission receipt.
- IN03 qualifies genuine saved inputs for all four strategies and full RTH transitions, with repeat Run/reload and no implicit preparation.
- IN04/IN05 connect the actual Development source route, normal financial authority, independent exits and compatible minimum recovery. IN05-S.Q is qualified after IN01.I wiring and before ordinary application financial Runs, including API calls; G.2 separately governs authorized isolated recovery qualification setup. IN05-D.Q is the later Development binding. Backtesting does not wait for Development feed activation. No strategy replay or new broad resilience design is introduced.
- IN06 qualifies actual deployed HTTP/store/native/UI startup and the Morning Bull profit-first UI sequence, followed by loss/No Trade and all eight current financial cases. Existing scoped evidence is reused only where applicable.
- IN07-B and IN07-D activate their respective qualified modes only when instructed. Backtesting activation may follow IN06-B.Q while Development remains stopped. Existing mode exclusivity is preserved; simultaneous stacks are not required.

This is one shared remaining integration register, not eight additional BS tasks. Current acceptance is 1/8 packages (12.5%): IN00 build-only. The prior BS01–BS06/nonfinancial UI and 8/8 isolated financial proofs remain accepted at their actual scope. No 100% end-to-end completion claim is permitted while the unified application or activation gates are pending. The default Morning Bull route, explicit preparation, saved date-range reuse and in-memory calculation requirements above remain unchanged.


## 15. Five revision 0.6 clarifications

Implementation revision 2.4 F.1–F.5 and G own the detailed contracts; these are startup/Run consequences, not additional BS or IN packages. Existing BS01–BS06 and eight controlled financial cases remain accepted at their actual scope.

1. **Explicit mode dependencies:** IN01.I → IN05-S.Q → IN01-B.Q → IN02-B.Q is the first financial backtesting UI route. Genuine four-strategy/full-session work follows IN03; IN06-B.Q can complete without Development. IN04-D.Q → IN05-D.Q → IN02-D.Q → IN06-D.Q is the Development readiness route. Final integration acceptance still requires both; activation needs the respective instruction.
2. **Lifetimes and Run admission:** infrastructure/connections are host-owned, selected prepared data is immutable/reusable, and backtesting clocks/cursors/claims/accounts/actors/results are run-scoped. The existing isolation mechanism must be named before implementation. Orders/fills/close work can outlive Stop or UI cancellation and cannot be reset or dropped to admit the next Run. Original material callbacks stay with their owner. Development account state is persistent. Use the existing cases as a same-host profit/loss/No Trade/repeat sequence to check fresh state and prevent leakage.
3. **Repeated-run comparison:** reuse original source coordinates/times/settings and compare equivalent business results. Create fresh run/source/ownership/evaluation/decision/financial identities under their contracts; never demand identical run IDs or attach historical effects by strategy/date. Reuse the existing qualified normalization/mapping and preserve exact links within each run.
4. **Early performance gate:** record provisional numeric targets and existing limits at IN00; use the early bounded IN01 actual-path measurement to freeze full-session budgets before IN03 implementation and estimate wall time before a long run. Keep ordinary resident market/idle quote advancement in memory, reusing the existing emulator input path. No per-row worker/ACK/proof/file/SQL overhead; required financial commits and declared decision-audit boundaries remain. The 120-second short-case limit stays in force; startup/load/Run/financial/query/Save timing is labelled separately without hiding run-specific setup.
5. **Bounded results and UI:** retain distinct configured limits for prepared data, incremental strategy memory, financial-host memory, retained typed results, HTTP pages, the 4,096-row UI window and 16 MiB legacy export. Use existing bounded cursor/window queries and authoritative retained results so older rows can be viewed without rerunning strategy. Report projection/Save limits separately from execution; a real retained-result failure remains explicit and reconciles material work. No silent truncation, unbounded memory or automatic quota increase.

Morning Bull profit through the actual backtesting UI remains the first usable milestone. No new strategy, emulator, storage framework, broad outage campaign, concurrent-mode support or research rerun is added. Current documentation-only authorization and stopped Development remain unchanged.


## 16. Three revision 0.7 clarifications

Implementation revision 2.4 G.1–G.3 governs these changes; no IN or BS package is added.

1. **Build before runtime integration:** IN00 accepts the compatible baseline build and dependency inventory, not working typed adapters that IN01/IN04 have not implemented. Provisional targets come from existing evidence; the early IN01 actual-path profile freezes budgets before IN03. Final actual mode bindings/package are qualified downstream. Startup or a build must never fabricate Ready state to close a planning dependency.
2. **Bounded recovery qualification setup:** before ordinary financial API/UI Runs, IN05-S.Q still requires the compatible current recovery runtime to pass. Its separately authorized private qualification setup may create real pending/already-filled test states through existing qualified financial code, with declared resources, normal durability and distinct setup/recovery receipts. No ordinary client bypass, live/Development account mutation, fake ledger state, duplicate recovery submission or strategy replay is permitted. This documentation update authorizes no setup or financial execution.
3. **Financial refresh independent of workflow rows:** use existing run/financial revisions or affected-row queries so later order/fill/fee/close/reconciliation facts update current-run UI even without a new workflow row. The workflow cursor and immutable decisions are not rewritten. Reconnect or page reload reads the latest authoritative financial view; duplicate/stale replies cannot regress it. Original signal time, calculation outcome, financial closure and Save status remain separate. Reuse the current query/notification mechanisms and bounded display windows; no new transport or strategy rerun. Verify this within the existing UI lifecycle matrix.

At revision 0.7 the historical integration register was eight packages with 0/8 accepted; current revision 0.8 is 1/8 accepted (12.5%), IN00 build-only; existing 8/8 financial proofs remain accepted at their recorded scope. Development stays stopped, DR1/SB1/V33/original V8 and current data stay preserved, and all activation remains separately authorized.

## 17. Revision 0.8 — governing prepared RAM source and financial boundary

This section aligns startup and Run with implementation 2.6, snapshot design 1.6, specification 1.5 and [bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md). It supersedes conflicting historical assumptions in sections 11–16. It adds no BS packages, preparation framework, strategy changes or blanket qualification campaign.

1. **Prepare explicitly once; load saved state.** The existing configuration editor stores each selected range/settings revision and prepared values. Startup loads the last saved configuration and selected prepared session into resident typed memory. Selection reuses that immutable context; no implicit Prepare, import, publication, validation campaign, archive hashing or repair occurs on startup or Run. Missing or unsupported saved data is explained and requires an explicit user preparation action. Fresh Run state is separate from loaded data and reusable host infrastructure.
2. **Prepared historical RAM is the default source.** Run advances the resident arrays through the same C# workflow, risk, single actor, broker/emulator and exit-policy economics. It does not require a native replay process, original-source actor command, SQL market journal or second source-certification loop per Run or per observation. A native backend is optional, separately qualified and measured. A historical calculation result, native Apply and native ACK are different facts; none is a durable order/fill/accounting receipt.
3. **Ordinary observations stay in memory.** Decode/load and source identity verification belong to explicit preparation or selected-data load; Run carries the already established identity and original coordinates. Ordinary source/price/indicator advancement and pure strategy/protection calculation perform zero SQL, source-actor persistence, per-row readback, JSON/MessagePack encoding, canonicalization, hashing or subprocess IPC. Existing source-intake/monitor encoding and journal-backed receipt contracts are implementation work to replace, not accepted exceptions. Typed duplicate/continuity checks remain bounded in memory. Financial-boundary persistence and explicitly required targeted qualification evidence are retained and measured separately.
4. **Independent ordered exits and honest source coverage.** All relevant ordered prices/extreme changes reach the existing C# monitoring policy, including raw-price exit conditions without ITI. Only actual ITI/milestone events enter the serialized five-operator strategy dispatcher. Source/exit progression continues while real exposure, pending close or unknown outcome exists, even after UI Stop disables strategy entries. The sole price/quote pump must not await a future fill while holding up the observations needed to produce it; use the existing separated financial completion ownership and explicit ordering. Genuine prepared quotes drive quote-dependent emulation; trade-only input does not imply bid/ask or executable spread. Persist source kind and actual coverage; synthetic controlled, historical genuine, trade-only and live sources remain distinguishable. Preserve raw/native coordinate domains and original nanoseconds rather than inventing a native receipt or relabelling ordinals.
5. **Durable financial changes remain durable.** The ordinary market input path is best effort and is never a strategy-replay queue. Existing risk/authority checks, actual order submission/unknown outcome, fills, commissions, financial postings, reconciliation and required protection/recovery state retain their normal durable writes. Attach exact provenance at the material boundary without requiring a database row for every earlier tick. Preserve actual pending-close identity and recovery without strategy replay. Gap/overflow/Stop faults cannot release a financially active owner, infer a missing quote or announce fake flatness. Existing broker/ledger/ownership readbacks determine closure. The new producer and consumer contracts must explicitly qualify this RAM/protection boundary; simply bypassing existing committed-anchor guards is prohibited.
6. **Reuse qualification and existing bounds.** Current shared integration acceptance is **1/8 packages (12.5%), IN00 compatible build only**. Historical BS01–BS06, SP16–SP19 and eight controlled financial passes remain scoped evidence, not acceptance of the new bridge or deployed UI. Qualify the minimum real producer/consumer adapter with Morning Bull profit first, then loss/No Trade and the existing downstream cases; use focused gap/Stop/exit/recovery checks where missing. Keep the **120-second** bounded-case ceiling and measure startup, load, Run, financial completion and Save separately. Keep **128 MiB incremental strategy/replay** scope; prepared data, financial-host memory, retained results, HTTP/UI windows and exports retain their separately declared bounds. Do not hide setup in timings, silently increase quotas or claim unknown costs are zero.

Documentation only: Development, financial execution, builds and tests remain stopped. DR1/SB1/V33/original V8, historical evidence, research baselines and current IFM data remain preserved. Revised contracts require future implementation and qualification before activation; no readiness or end-to-end completion is asserted by this revision.


## 18. Late-fill protection handover — revision 0.9

[Bridge design 2.6](ES-Daily-InMemory-Financial-Bridge-Design-v1.md) section 11.2.1 and [implementation plan 2.6](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md) govern the narrow late-fill contract and focused tests. Observation coverage must be established before the first possible unreported execution. Initialize at the actual execution/source cut, not callback/commission-arrival time or the latest price. PreparedHistorical uses immutable source indices; LiveNative requires bounded retention or a qualified equivalent incremental tracker. Catch-up meets ongoing monitoring exactly once, without gaps, duplicate application or future-data exposure. Preserve current fill/fee facts and stop/matching/cost semantics.

Required source/exit progression does not wait for a future fill or commission. A stop discovered during catch-up remains latched to the same durable financial close, using normal actual executable inputs, never an invented historical fill. Missing/ambiguous cuts, coverage gaps or overflow retain financial ownership/protection, fence new entries and report the fault. UI Stop/Save cannot discard financially owned observations. This is financial-monitor catch-up, not entry-strategy replay; no per-tick SQL, encoding or hashing is introduced.

Qualification covers delayed fill and commission notification after an extension/stop touch, equivalent protection state at the same cut, once-only boundary/duplicate handling, insufficient retention/unknown cuts, cancellation and zero ordinary-source SQL. Delayed reporting does not justify claiming identical realized fills/PnL. Existing IN01/IN05 gates and 120-second case/memory limits apply; no package or broader recovery framework is added.

[Exact prior revision 0.8](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.8.md) is preserved. Documentation only: no code/configuration/schema changes, builds, tests, services or financial execution. Development remains stopped; preserve DR1/SB1/V33/original V8 and current data. Integration qualification remains 1/8 (12.5%), IN00 build readiness only.

## 2026-12-28 financial startup checkpoint

The ordinary resident financial path now prepares its clean financial starting database at Host startup. It uses normal definition/deployment/funding APIs, verifies no trading history or grant, stops all preparation owners and freezes that exact owned database. Subsequent Runs clone only this seed and create fresh run/source/clock/database/NATS/emulator/grant state. Unchanged prepared inputs remain in memory. Completed trading Runs are never reused as starting state.

Two actual Morning Bull profit UI Starts passed with the same prepared seed and different financial resources: each USD100,000 to USD101,248, flat and retired, all 9 source trades charted, all 36 snapshots/180 decisions persisted and zero audit recording failures. Run totals were 37.489 s and 35.598 s; actual source replay was 3.324 s and 2.141 s. Approximately 29 s of audit drain/service shutdown remains visible after replay. Initial managed startup including clean preparation was 27.325 s; a normal restart reused that preparation in 127 ms without creating another seed or Run.

This remains the existing eight-second controlled fixture, not a full morning. Full crash recovery and Development activation are deferred; DR1/SB1/V33/V8 are preserved. See implementation-plan section72 and the actual scoped acceptance evidence for final artifacts and limitations.

## Current checkpoint — 2026-12-29 v3 audit tracking; genuine UI run pending

The cold audit tracking correction and 15 focused checks produced Core 06a8309f…; the other 18 critical modules, Control and UI remain unchanged. Package 2a0b523da756133fb31e97d52c2dc36437142f13ff7b6c4047170ef253f14ed2 passed two new actual normal pending-close/filled-close scoped recovery proofs; receipt SHA256 40514f05e4298cff5c5ca72e2a08e47e5bef06642d070c38411f39369e17ef55. V2's normal Saved archive74d810c3… preserves its original AuditFailed status and independently restored complete typed results. The original failures and all eight-case reason-unavailable flags are unchanged.

Root started actual genuine native-UI v3 run 91fb700c-8bc2-4b2f-b03e-129d374e32c1, generation 1, source epoch c46729bb-913c-4996-a7d0-c3553a48d718 at 01:44:14.998 ET with financial ownership active. This is a Running checkpoint only; complete audit, normal save/readback, final financial join and performance acceptance are pending. The fresh ordinary profile reuses pinned v2 genuine strategy/regime/calendar/source/financial inputs and captures its new private-resource NATS baseline after qualification. The [implementation-plan checkpoint](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#current-checkpoint--2026-12-29-v3-audit-tracking-genuine-ui-run-pending) links actual package/tests/receipt/profile evidence.

Development stays stopped. Full crash recovery, overall Development acceptance, 3:45 p.m. flatten policy, full-RTH qualification and post-acceptance legacy deletion remain open. Preserve DR1/SB1/V33/V8, research baselines, original failure evidence and saved results. No genuine AuditComplete/Saved acceptance is claimed.
## AuditComplete checkpoint — 2026-12-29 v3; normal save still pending

The actual genuine v3 UI run `91fb700c-8bc2-4b2f-b03e-129d374e32c1` (generation 1, epoch `c46729bb-913c-4996-a7d0-c3553a48d718`) completed all 114,371 observations and 303 selected Morning Bull No Trade groups. Its financial owner is flat, drained, joined and release-qualified. Independent source and financial checks passed. Source/financial runtime was 270.3863098 seconds, not a 120-second full-morning pass. Its original audit is Complete with 8,484 events, 1,212 finalized snapshots, zero drops/unconfirmed/pending groups; Root observed that state in the shared UI.

Normal UI Save is **Saving**; persisted archive/hash/size and normal archive/database readback remain pending. The [implementation-plan AuditComplete checkpoint](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#auditcomplete-checkpoint--2026-12-29-v3-normal-save-still-pending) links the actual output and independent proofs. No final Saved or overall Development acceptance is claimed. Preserve original eight-case exit-reason flags and v2's saved audit failure. Development, full crash recovery, 3:45 p.m. flatten, full-RTH and post-acceptance legacy-removal gates remain open; DR1/SB1/V33/V8 and research baselines stay unchanged.
The [strict completed-run proof](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/independent-genuine-v3-completed-financial-audit-proof-v1.json) passed 18/18 source, financial and audit checks, including the same actual 37 resident objects and unchanged lifecycle counters at RunJoined. Its save-integrity acceptance remains explicitly pending.

## Final checkpoint — 2026-12-29 genuine Morning Bull UI qualification passed

The current narrow genuine Morning Bull native-UI request is **3/3 stages complete (100%), PASS**. Actual run `91fb700c-8bc2-4b2f-b03e-129d374e32c1` (generation 1, epoch `c46729bb-913c-4996-a7d0-c3553a48d718`, qualified package `2a0b523d…`) completed all 114,371 original price observations and 303 explained No Trade rows with its normal financial owner active. Independent checks prove the same 37 resident objects/lifecycle counters at RunJoined, flat/joined/released financial state, USD100,000 cash, no orders/fills/positions and complete lossless audit: 8,484 events, 1,212 finalized snapshots, zero drops/unconfirmed/pending groups.

Normal UI Save is **Saved**. Artifact revision/SHA256 `299017dbf51fc84d9c42b5846b82318a3886dbfee1049bb958647e193fb62317` stores 24,319,331 bytes. The normal archive reader and cross-SQL proof restored/verified 303 batches, 1,212 snapshots, 6,060 decisions and all 8,484 audit events. Source/financial time was 270.3863098 seconds; separate cold Save was 124.6225778 seconds. This is not a 120-second full-morning performance pass. The [implementation-plan final checkpoint](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#final-checkpoint--2026-12-29-genuine-morning-bull-ui-qualification-passed) links actual Saved/readback/financial proofs and the aggregate dossier.

Only this scoped request is complete. Development stays stopped; full-RTH, 3:45 p.m. flatten policy, broader Development acceptance and post-acceptance legacy removal remain pending; full crash recovery remains deferred. Original eight-case reason flags, v2's saved audit failure, prior failures, genuine rules/source/calendar, DR1/SB1/V33/V8 and research baselines remain unchanged.
## Earlier R24 evidence checkpoint — superseded by final Backtesting qualification

The current scope is the same C# high-performance snapshot workflow, Router2.1 single selection and normal financial owner. [independent 12-case comparison](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/strategy-router-r21-implementation/current-databento-comparison-final-r24-v1/comparison.md) records12passed genuine cases, and [actual full-RTH financial proof](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/strategy-router-r21-implementation/full-rth-router-r24-cold-v1/actual-host-v1/financial-full-rth-proof-r24-v2.json) records actual full-day coverage/15:45 exit rather than an unrun promise. Results use the Backtesting database, asynchronous binary audits and shared eGui projections; optional export is not a prerequisite for strategy completion.

Startup/load, Run/replay, financial completion, audit and Save measurements remain separate. The full-RTH joinedRun was 993.882 s and Save 0.150 s; no full-day 120-second or unknown-memory pass is claimed. The [R24 gate matrix](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/strategy-router-r21-implementation/backtesting-acceptance-reconciliation-r24-v1/gate-matrix.md) lists only the remaining application acceptance gaps: repeat/reload/fresh-state, actual UI action/refresh, control/SaveRetry/Discard/revision, complete package/config freeze, declared budget evidence and safe rollback/activation handoff. Reuse existing unchanged preparation and compatible evidence; do not restart preparation or the research campaign to close unrelated controls.

IN04-D/IN05-D/IN02-D/IN06-D/IN07-D remain Pending and Development stopped. Full crash recovery remains deferred and physical legacy removal awaits accepted delivery. [Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.9-before-r24-backtesting-acceptance-archive.md](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.9-before-r24-backtesting-acceptance-archive.md) preserves exact prior status bytes, SHA256 `c666d1fa9c6c1c9a7085e12eef5801200277435ead6346ca2c70b9f0c74a40ae`.

### Forward envelope recorded before the completed repeat — historical target definition

The current request explicitly reuses the qualified R24 evidence. Record the actual composition: twelve application HTTP/financial cases, actual native Start/Stop/Save and fresh repeat commands, and native saved full-RTH review through the same shared presentation path. This does **not** claim eight actual native profit/loss clicks. Preserve the exact executed list and all financial/source/audit receipts. Complete native display acceptance remains Pending until all 32 ordinary fields are verified on the separately pinned UI successor; backend-only presence cannot close it.

Before the next financial full-RTH repeat, the current engineering target is explicitly selected: accepted replay through joined/flat completion at most 1,200 seconds; cold startup at most 60 seconds; selected prepared load at most 10 seconds; asynchronous audit and Save each at most 60 seconds. The existing controlled short-case ceiling remains 120 seconds. Retain distinct scopes: 128 MiB incremental strategy/replay, 128 MiB prepared-profile payload and a 4 GiB financial-host process guard. Do not call the process guard a total infrastructure-memory measurement. These are forward qualification targets based on the observed first full day, **not** a retroactive pass or a claim that this exact numeric envelope had earlier user approval. Measure the one authorized successor full-RTH repeat against them after the full native control gap is cleared. No risk, execution, margin, accounting or financial-durability safeguard changes.

Bounded rollback/handoff means normal owned stop and financial entry disabled, preserving data and material ownership. A known-failed R23 financial route is not an active fallback. Development activation, full crash-restart clearance and physical legacy removal remain deferred/outside this Backtesting qualification. Missing evidence remains Pending.


### Final Backtesting qualification checkpoint — 2026-12-30

**Backtesting qualification/readiness: 6/6 scoped gates passed (100%)** — IN05-S.Q, IN01-B.Q, IN02-B.Q, IN03-B.Q, IN06-B.Q and controlled IN07-B use/withdrawal. [final scoped acceptance](C:/Users/basil/Documents/Codex/2026-12-14/i-x20/strategy-router-r21-implementation/backtesting-acceptance-reconciliation-r24-v1/final-backtesting-scoped-acceptance-v1.json) pins the actual admission-compatible UI successor manifest, original twelve financial cases, thirteen presentation-only preparations with unchanged strategy/cost inputs, scoped recovery, actual native controls, saved readback, runtime/memory and normal-stop evidence. This explicitly composes twelve application/API financial cases with actual native command/shared-view evidence; it does not claim eight native profit/loss clicks.

The new native full-RTH Run `7b4bbb3d-b498-41b3-973a-9785636f17b7`, generation1, Dec23 profile3, consumed all188929source observations and produced62workflows/188processed decisions/312complete binary audit events. Two fills closed the actual MorningBull position through the independent15:45 policy; net$1033.00 and final cash$101033.00 match the earlier full day. The8-check repeat proof compares exact source-generated times, branches, operator states/reasons and numeric evidence explanations, mapping only the run-specific epoch text; fresh run/source/financial identities remain separate. It does not claim every unexposed snapshot field was individually compared.

The prospective envelope passed: joined946.820s of1200s, process cold startup34.039s of60s, data load4.211s of10s, asynchronous audit2.921s of60s, Save0.165s of60s. Actual prepared payload101417783bytes is within128MiB; the inherited older ready-index byte count is not used. Managed financial-host peak858677248bytes and UI lifetime peak881045504bytes remain separate from the128MiB incremental strategy/replay proof and shared Docker memory. G.3 observed Open1→Flat0 and retirement with the same62workflow rows. Root verified32/32ordinary Market Outlook controls in the completed native view and saved catalogue without replay.

Host75504 and UI12564 were normally stopped; no files/databases/namespaces were deleted. Backtesting is qualified and ready for the normal accepted launch/use path, but no host or financial entry route is left running. Safe withdrawal is normal owned stop/financial-disabled handoff, never the known-failed R23 financial route. Development source/authority/UI/package/activation, full crash recovery and physical legacy deletion remain pending/deferred. DR1/SB1/V33/originalV8/additionalTFBridgeV8/frozenR24 pins and all historical failures are preserved. The obsolete first SQL-reader error is a retained tool failure corrected by the already-qualified v2 reader against the same saved result; no strategy replay occurred.

