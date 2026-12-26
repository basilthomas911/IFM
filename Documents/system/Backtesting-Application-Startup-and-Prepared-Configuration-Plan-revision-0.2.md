# Backtesting API startup, reusable date-range configuration and strategy editor

Revision: 0.2 — documentation only. Implementation and performance remain unqualified.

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

Selecting any already covered strategy or subset of strategies reuses the same prepared configuration. Enabling a covered strategy is a run selection, not a reason to prepare again. If dates, settings or required coverage change, the user explicitly applies and prepares that change. Do not silently reuse old settings merely because dates match; select the saved revision the user chose. Overlapping-range merging and generic caching are unnecessary in the first implementation.

## 3. Three lifetimes

| When | Minimum work |
|---|---|
| Explicit Create / Apply and Prepare | Calculate missing preparation once; save a completed configuration and bundle atomically. Import existing qualified prepared values where available. |
| API starts or a saved range is selected | Load/decode saved configuration and prepared records into one resident immutable context; establish reusable services once. |
| Run is pressed | Create fresh mutable state, advance virtual time through resident records, evaluate the same C# workflow and collect results in memory. |

Loading is reading/decoding saved data. It must not hide preparation, publication or source qualification. A repeat selection of the resident range is a reference lookup. One resident dataset and one active run are sufficient.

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

An explicit prepare/save operation validates/prepares its changed inputs once and publishes the completed configuration plus bundle references atomically. Failure leaves the previous completed configuration selected. Run results cannot modify prepared rows. Preserve original research archives; save compact prepared records rather than one database row per raw tick or copies of entire research archives. A saved range must not depend on re-reading its original archive during Run.

Database schema installation is an explicit installation/update operation. Normal startup only reads saved rows. Missing/unreadable/unsupported payloads produce one actionable load error without automatic checking, migration or rebuilding of prepared data.

## 5. Exact application and execution route

Extend the existing persistent `TomasAI.IFM.Application.Backtesting.Host` API/control host used by the Backtesting launcher and UI. Keep a single server session; do not start a second API server per case. Reuse the candidate `IMPreparedContext` / `IMWaveRunner` composition and the normal C# strategy workflow/policies as the minimum resident execution path.

For this nonfinancial profile, replace the existing UI Run dependency on `BacktestingProcessRunEffects.ResetAsync` / `PrepareAsync`, `PrepareRuntimeMetadataAsync` and per-run worker preparation with a resident session call. Keep the old financial/component qualification paths separate; do not remove their safeguards or relabel their evidence.

The existing IM loader is short-wave/SyntheticControlled-specific, and `PreparedWave` currently decodes MBP10 records and bounds its source to 4,096 records. It is not already a genuine full-session Trades loader. BS01/BS02 must provide the small typed-data adapter required for the saved bundle, reusing the existing `ResearchCorpusRunner` historical session reader/generator and prior-history inputs where appropriate. Keep its existing calculation ownership; do not invent a second strategy calculator, fabricate quotes, relabel synthetic input as authentic, or simply remove row/byte limits. Preparation-time source decoding/qualification stays in explicit preparation.

Native-process feed qualification and a separate supplied-snapshot execution mode are deferred from this minimum startup delivery. They must not be hidden prerequisites of the one default Morning Bull route.

## 6. Startup, selection and the complete Run boundary

**Startup:** select Backtesting mode; connect to the persistent store; load the last completed saved profile/bundle; construct reusable services; display Ready. With no saved profile, display Configuration Required and wait for explicit configuration.

**Selection:** resolve an already prepared date range; load its persisted records once if not resident; display Data Ready. An unprepared range asks for explicit preparation. Listing/selecting saved ranges performs no source qualification. API restart restores the last completed selection without regenerating data.

**Run:**

1. Capture the selected immutable configuration/data references and create fresh case-local state.
2. Advance the virtual clock directly through recorded availability/sequence order. Generate ITI/price-milestone triggers through the selected existing calculation path, capture immutable snapshots and evaluate the same five C# operators.
3. Collect snapshots, decisions, status/chart updates and result summaries in bounded memory. UI delivery is batched and cannot pace the replay at market wall-clock speed.
4. Finish replay and return results. Save completed/partial results using the existing result mechanism in a separately measured finalization step.

From Run acceptance through replay completion there are **no database queries/writes, file/archive reads or hashing, NATS-dependent strategy exchanges, preparation, history commands, parameter publication/assignment, new processes or full host/container construction**. Use the existing in-memory workflow/audit sinks. This does not remove strategy decisions, causal ordering, cancellation or genuine timer behavior. Shared policy/services are resident; small mutable workflow/dispatcher instances may be case-local.

No broker, emulator, financial host or live feed is started by this profile. Future durable financial execution is a separate profile and is not advertised as memory-only.

## 7. Fresh state, memory and editing rules

Every Run receives a fresh run/evaluation identity, source epoch, availability cursor, virtual clock/timer queue, detector/wave state initialized from the saved seed, selection/capacity scratch state, cancellation source and output buffers. Do not carry previous extremes, position state, decisions or pending callbacks into the next run. A whole day's data may be resident, but operators see only inputs available at the current simulated cut.

One active run is allowed. Apply/Prepare and dataset replacement happen only when idle; editing draft fields does not change a running or selected saved configuration. Stop cancels and joins the case, discards its mutable state and returns to Ready only after that join. An unjoined/faulted case leaves the session unavailable with an explanation, without automatic rebuild or strategy replay. Application shutdown joins active work and releases the session; the preparation database remains intact.

Bound both the active input context and accumulated results. Persist the supported byte/row limits in the configuration contract; initially retain the existing approved short-case strategy/replay memory scope. BS02 must account for compact full-session records and result growth before claiming full-day support. Reject an oversized selection before Run with an explicit configuration action; never silently drop rows, spill replay to disk or disable limits. No multi-dataset cache, background preload scheduler or new memory-management framework is required.

## 8. Implementation sequence and follow-on editor

| Step | Deliverable | Minimum completion evidence |
|---|---|---|
| BS01 — fix ownership and bindings | Confirm the selected existing API/UI route, resident runner, saved-data adapter and case-local state; remove the minimum profile's dependency on per-run Reset/Prepare/worker startup | Exact call/source map and payload binding; no parallel host or strategy implementation |
| BS02 — save date-range preparation | Add/reuse persistent preparation storage and an explicit prepare/save operation; persist shared plus configured per-strategy inputs | One completed saved date-range configuration; interrupted save leaves the previous completed selection intact |
| BS03 — load the resident session | Startup and saved-range selection decode persisted values and construct reusable services | Restart restores the same revision; preparation/qualification/publication calls are zero |
| BS04 — run entirely in memory | Connect the existing Run action to fresh case-local replay over resident data | Repeat Morning Bull run reuses inputs, records five decisions per evaluation and does no replay database/file/messaging preparation I/O |
| BS05 — minimum UI and measurements | Retain existing controls/charts/captions and appended status; expose configuration/data loading, Ready, Running and result-save phases | One restart, two repeat runs and Stop/join coverage; separate startup/selection/first-decision/replay/finalization timings |
| **BS06 — four-strategy backtest configuration editor (follow-on)** | **After BS01–BS05 work, add the editor described below using their same persisted configuration contract and preparation actions** | **Save/reopen a range with all four strategy settings; switching among covered strategies causes no preparation; Run uses the selected saved values** |

BS01–BS05 must define backend settings for all four strategies so BS06 is a UI addition, not a replacement data model. Functional proof starts with the single Morning Bull route. BS06 does not create four engines, add broker execution, or imply that all four full-session cases have passed. These are six local steps, not six new SP packages; accepted IM/V33 evidence is unchanged.

### BS06 — required strategy backtest configuration editor

Reuse the existing Backtesting screen and consolidate the earlier Harness Case Editor TODO where appropriate; do not build a second editor application.

Minimum fields and actions:

- A saved date-range profile selector, profile name, start/end dates, data source, session timezone and replay coverage.
- A section for each of Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension. Show enabled/default run selections, configured strategy time windows, and the existing editable strategy/test parameters supported by the shared backend contract. Defaults come from that contract, not duplicate UI formulas or hardcoded strategy windows.
- Shared preparation settings once per range, with per-strategy settings kept in the same saved configuration. Show the saved revision and covered/prepared dates/strategies from stored metadata, without live qualification checks.
- **Create / Edit Draft**, **Apply and Prepare** and **Discard Draft**. Apply and Prepare is the only action that calculates changed preparation. Successful save atomically selects the completed configuration; failure preserves the previous selection.
- Selecting a saved range or toggling which already covered strategies to run only loads/selects saved data. It does not call Prepare. Run is available after the chosen saved data is resident.
- Explain unprepared coverage, unsaved edits or unsupported saved data concisely. Do not silently prepare, save/apply edits on Run, or replace missing fields with invented defaults.

Advanced parameter searches, optimization dashboards, new fault designers, overlapping-range merging and additional execution modes are outside BS06. Existing supported saved fault/test settings may be exposed without another framework.

## 9. Qualification and performance — keep it small

Use the existing expected Morning Bull decisions and a small focused set: atomic save/load; API/session restart with no preparation; two identical runs with independent mutable state and the same immutable inputs; cancellation/join; and an explicit configuration edit requiring one preparation. BS06 adds save/reopen and covered-strategy selection through that same API, not a new qualification matrix.

Measure cold startup, selected-data load, Run-to-first-decision, complete replay and result save separately. The run clock starts at Run acceptance after Data Ready; loading cannot be hidden in replay or preparation disguised as loading. Preserve previous failed SP16 attempts under their original end-to-end clocks. Keep the existing 120-second ceiling for the initial bounded Morning Bull case; it is a ceiling, not a target. A 9:30–16:00 session should run in minutes, without wall-clock pacing, but requires its own selected full-day measurement and explicit supported memory/time budget before acceptance. A short-wave pass is not full-day throughput proof.

## 10. Revision 0.2 review closure and authorization

The six review gaps are addressed: (1) in-memory I/O exclusion covers the entire replay; (2) the resident API/runner and old per-run route replacement are named; (3) the saved payload and short-wave adapter gap are explicit; (4) database/volume ownership and cleanup exclusions are selected; (5) full-session input/results bounds and fresh-state/Stop rules are defined; and (6) separate timing/acceptance boundaries and full-session evidence requirements are stated. The user's date-range reuse clarification governs all steps. BS06 is the requested follow-on editor.

This revision authorizes documentation only. No application/harness/native code edits, builds, tests, database changes, infrastructure launches, Development startup, financial execution, commit, push or baseline changes were performed or are authorized by writing this plan.
