# Backtesting API startup, reusable date-range configuration and strategy editor

Revision: 0.3 — documentation only. Implementation and performance remain unqualified.

Revision 0.2 is preserved in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.2.md), SHA-256 `10fde71466a98ae8b13a06961ff93b0d430384e6ff814f34b4f4e875107f91b2`.

Revision 0.1 is preserved in [the archive](Backtesting-Application-Startup-and-Prepared-Configuration-Plan-revision-0.1.md), SHA-256 `c89cec4af19fa50d0045628567abac76f1a0b6a0f9c747c67579a273314979e7`.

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

## 3. Three lifetimes

| When | Minimum work |
|---|---|
| Explicit Create / Apply and Prepare | Calculate missing preparation once; save a completed configuration and bundle atomically. Import existing qualified prepared values where available. |
| API starts or a saved range/session is selected | Load the saved range configuration and catalogue, then the selected session's persisted inputs into one resident immutable context; establish reusable services once. |
| Run is pressed | Create fresh mutable state, advance virtual time through resident records, evaluate the same C# workflow and collect results in memory. |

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

For this nonfinancial profile, replace the existing UI Run dependency on `BacktestingProcessRunEffects.ResetAsync` / `PrepareAsync`, `PrepareRuntimeMetadataAsync` and per-run worker preparation with a resident session call. Keep the old financial/component qualification paths separate; do not remove their safeguards or relabel their evidence.

The existing IM loader is short-wave/SyntheticControlled-specific, and `PreparedWave` currently decodes MBP10 records and bounds its source to 4,096 records. It is not already a genuine full-session Trades loader. BS01/BS02 must provide the small typed-data adapter required for the saved bundle, reusing the existing `ResearchCorpusRunner` historical session reader/generator and prior-history inputs where appropriate. Keep its existing calculation ownership; do not invent a second strategy calculator, fabricate quotes, relabel synthetic input as authentic, or simply remove row/byte limits. Preparation-time source decoding/qualification stays in explicit preparation.

Native-process feed qualification and a separate supplied-snapshot execution mode are deferred from this minimum startup delivery. They must not be hidden prerequisites of the one default Morning Bull route.

## 6. Startup, selection and the complete Run boundary

**Startup:** select Backtesting mode; connect to the persistent store; load the last completed saved range configuration/catalogue and last selected session's inputs; construct reusable services; display Ready/Data Ready once that session is resident. Do not load all sessions in the range into RAM. With no saved profile, display Configuration Required and wait for explicit configuration.

**Selection:** select a saved date range, then one session and a covered strategy subset; load that session's persisted records once if not resident; display Data Ready. An unprepared range/session asks for explicit preparation. Listing/selecting saved ranges performs no source qualification. API restart restores the last completed selection without regenerating data.

**Run:**

1. Capture the selected immutable configuration/data references and create fresh case-local state.
2. Advance the virtual clock directly through recorded availability/sequence order. Generate ITI/price-milestone triggers through the selected existing calculation path, capture immutable snapshots and evaluate the same five C# operators.
3. Collect snapshots, decisions, appended status messages, chart updates and result summaries in bounded memory. The existing UI/control output endpoints read this active in-memory run view, tagged with its run ID and saved configuration revision, rather than stale database projections. UI delivery is batched and cannot pace the replay at market wall-clock speed. Keep existing chart captions; genuinely unavailable data remains unavailable.
4. Finish replay and return results. Save completed/partial results using the existing result mechanism in a separately measured finalization step. Mark the replay outcome separately from result-save status. On a save failure, show **Completed — results not saved**, retain the available in-memory result and offer an explicit Retry Save. Retrying save must not repeat strategy evaluation or preparation. Use the original result/run identity with the existing result store so a retry does not create a second result.

From Run acceptance through replay completion there are **no database queries/writes, file/archive reads or hashing, NATS-dependent strategy exchanges, preparation, history commands, parameter publication/assignment, new processes or full host/container construction**. Use the existing in-memory workflow/audit sinks. This does not remove strategy decisions, causal ordering, cancellation or genuine timer behavior. Shared policy/services are resident; small mutable workflow/dispatcher instances may be case-local.

No broker, emulator, financial host or live feed is started by this profile. Future durable financial execution is a separate profile and is not advertised as memory-only.

The existing completed/partial result remains available in the same in-memory view after replay. Never present an older persisted run as the current result. Because this profile is nonfinancial and memory-only during replay, API process termination can lose unsaved output; do not add automatic replay or a new recovery service. Keep at most the bounded active/latest result. Before replacing a result whose save failed, require an explicit Retry Save or Discard; do not silently lose it or accumulate an unbounded history in RAM.

## 7. Fresh state, memory and editing rules

Every Run receives a fresh run/evaluation identity, source epoch, availability cursor, virtual clock/timer queue, detector/wave state initialized from the saved seed, selection/capacity scratch state, cancellation source and output buffers. Do not carry previous extremes, position state, decisions or pending callbacks into the next run. A whole day's data may be resident, but operators see only inputs available at the current simulated cut.

One active run is allowed. Apply/Prepare and resident-session replacement happen only when idle; editing draft fields does not change a running or selected saved configuration. Run selection, editor drafts and the completed saved configuration are distinct values, not separate services. Stop cancels and joins the case, releases mutable execution state, retains any bounded partial result and returns to Ready only after that join. An unjoined/faulted case leaves the session unavailable with an explanation, without automatic rebuild or strategy replay. Application shutdown joins active work and releases the session; the preparation database remains intact.

Bound both the active input context and accumulated results. Persist the supported byte/row limits in the configuration contract; initially retain the existing approved short-case strategy/replay memory scope. BS02 must account for compact full-session records and result growth before claiming full-day support. Reject an oversized selection before Run with an explicit configuration action; never silently drop rows, spill replay to disk or disable limits. No multi-dataset cache, background preload scheduler or new memory-management framework is required.

## 8. Implementation sequence and follow-on editor

| Step | Deliverable | Minimum completion evidence |
|---|---|---|
| BS01 — fix ownership and bindings | Confirm the selected API/UI route, resident runner, saved-data adapter and case-local state; define one-session Run and the setting-to-C# binding list; remove per-run host/worker preparation from this profile | Exact call/source map, session boundary and field consumers; no parallel host or strategy implementation |
| BS02 — save date-range preparation | Add/reuse persistent storage and explicit prepare/save with the small change-impact table; persist shared plus configured per-strategy inputs | Atomic save; unchanged data reused; metadata/no-op edits cause no preparation |
| BS03 — load the resident session | Separate load-only operations from preparation; load the saved range catalogue plus one session and construct reusable services | Restart restores the saved selection; preparation/qualification/publication calls are zero |
| BS04 — run entirely in memory | Connect Run and the existing UI result reads to fresh case-local replay and an in-memory result view | Repeat Morning Bull run reuses inputs, records five decisions per evaluation and does no replay database/file/messaging preparation I/O |
| BS05 — minimum UI and measurements | Retain controls/charts/captions and appended status; expose load, replay and result-save phases and failed-save handling | Restart/repeat/Stop coverage, current-run UI output, explicit save retry without replay, separate timings |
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

Before a field becomes editable, BS01/BS02 must record its backend field name/type, units, existing default, supported values/range, exact consuming C# policy/reader, and preparation impact. BS06 renders that same contract for all four strategy sections; it must not invent a separate UI model or duplicate validation/strategy formulas. A value may round-trip through storage yet be ignored by the runner, so persistence alone is not acceptance. Unsupported/unbound values are displayed read-only with an explanation until an actual binding exists. Window edits must reach the existing workflow's configured session inputs; saving a different clock label is insufficient.

Advanced parameter searches, optimization dashboards, new fault designers, overlapping-range merging and additional execution modes are outside BS06. Existing supported saved fault/test settings may be exposed without another framework.

## 9. Qualification and performance — keep it small

Use the existing expected Morning Bull decisions and a small focused set: atomic save/load; API/session restart with no preparation; two identical single-session runs with independent state and the same immutable inputs; cancellation/join; metadata/no-op edits with zero preparation; one affected-data edit with explicit preparation; and result-save failure/retry without replay. BS06 adds a small field-to-consumer binding and save/reopen check for each of the four strategies plus covered-strategy selection through the same API. Reuse the same fixtures; do not add a new qualification matrix or repeat financial lifecycles for an editor binding.

Measure cold startup, selected-data load, Run-to-first-decision, complete replay and result save separately. The run clock starts at Run acceptance after Data Ready; loading cannot be hidden in replay or preparation disguised as loading. Preserve previous failed SP16 attempts under their original end-to-end clocks. Keep the existing 120-second ceiling for the initial bounded Morning Bull case; it is a ceiling, not a target. A 9:30–16:00 session should run in minutes, without wall-clock pacing, but requires its own selected full-day measurement and explicit supported memory/time budget before acceptance. A short-wave pass is not full-day throughput proof.

## 10. Revision 0.3 review closure and authorization

Revision 0.2's six closures remain in force. This revision addresses all four remaining clarifications: (1) preparation is saved for a range but the initial Run loads/executes one session; (2) each editable setting requires an exact typed C# binding, with unsupported fields read-only; (3) run selection, metadata/no-op changes and affected-data preparation are separated; and (4) current UI outputs use bounded in-memory results and failed result saving has an explicit retry/discard path without replay. The user's date-range reuse requirement governs all steps. BS01–BS06 remain the complete local sequence; no work package or separate service is added.

This revision authorizes documentation only. No application/harness/native code edits, builds, tests, database changes, infrastructure launches, Development startup, financial execution, commit, push or baseline changes were performed or are authorized by writing this plan.
