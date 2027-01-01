# Resident backtesting financial runtime and run contexts

Revision: **1.1**, 2026-12-28 — selected minimal C# backend: resident actors with existing isolated financial data snapshots.

The user selected this implementation scope. **The backend choice is settled.** It supersedes revision 1.0's zero-database-clone and shared Run-scoped ledger migration requirements. The goal is the minimum working C# comparison/fallback before the future Rust engine, using the existing financial code.

[Revision 1.0 is preserved exactly](Backtesting-Resident-Financial-Runtime-and-Run-Contexts-Design-revision-1.0-archive.md), SHA-256 `daad1baed49f8ce87f5a6ac8d69b1b619cb6284825db117f06e1cb3ebc05268b`.

**Current scoped acceptance (2026-12-29):** the ordinary Host implementation is qualified for eight short SyntheticControlled profit/loss financial cases using the same exact 37 resident objects and fresh financial state per Run. Six results have normal saved artifacts; two have independently verified external source-owned archives with original SaveFailed and later RAM Discarded states retained. The prior 2/5 count was a component checkpoint, not the current lifecycle status. [Current integration register and evidence](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#current-scoped-acceptance-checkpoint--2026-12-29) distinguish this proof from remaining genuine Morning Bull financial/UI, broader correlation/exit-reason and Development gates. Development stays stopped; preserve DR1/SB1/V33/V8, research, existing financial data and prior failures. Full crash recovery remains deferred.

**Later follow-up:** actual controlled Morning Bull UI profit `034cb568-…` passed and normally saved 17,034,076 bytes; prospective receipt correlation and exponential-entry-threshold reason/time/monitor ordinal are independently proven. Genuine attempt `8497ba59-…` failed before first decision on native ordinal versus financial delivery sequence, with zero snapshots and unused financial authority still retained. Audit is Pending with zero groups. Correction and normal scoped resolution are in progress; no genuine UI pass or final stop is declared. See the [current follow-up checkpoint](ES-Daily-Strategy-Data-Snapshot-Implementation-Plan-v1.md#current-follow-up-checkpoint--controlled-ui-passed-genuine-retained). Broader 3:45 p.m./full-RTH policy and Development gates remain pending; original eight-run reason-unavailable flags stay unchanged.

## 1. Required behavior

Initialize the application service container, selected 36 supervisor actors, actual single submission actor, broker/observation services and NATS connection owners once. The actual executor counts as the 37th actor even though it is outside the ordinary supervisor population. Every ordinary Run reuses those exact objects and physical submission worker.

A Run receives an isolated state context and a private financial database snapshot copied from the same qualified, frozen, unused clean seed. **The snapshot is data isolation, not a new actor/application startup.** It does not execute schema installation, deployment/configuration publishing, funding commands or history preparation again. Logical account, book and portfolio identities may repeat safely because existing SQL reads/writes select the original Run's private database.

There is one application-group NATS account, credential set, subject namespace, stream/consumer setup and connection owner. Ordinary Run never creates another NATS account, reloads its server, starts/replaces actors or reconstructs DI. Group ownership survives Run retirement and asynchronous audit completion.

Shared-database RLS/composite-key migration is not required for this C# delivery. Its newly authored, unselected installer/test sources were archived outside the product with verified hashes; they are research/design material, not an active backend or a remaining acceptance gate. No existing IFM database is migrated.

## 2. Lifetimes

| Lifetime | Contents | End condition |
|---|---|---|
| Application | One container/supervisor; exact 37 actor objects; physical executor worker/watchdog; stable financial/broker/observation service ports; NATS group/connection owners; immutable prepared configuration | Actual application shutdown after owned Runs join; never ordinary Run completion |
| Saved configuration | Prepared history, selected source/session inputs, strategy/policy/broker/cost settings, qualified initial financial seed and reusable definitions | Explicit configuration/source change prepares only affected data; restart reloads saved preparation |
| Run | Identity/source epoch, private financial snapshot, replay clock/scheduler, strategy/emulator/order/position state, financial caches, grant/ownership state, protection state and results | Release original state only after its material/source/audit owners have joined |
| Financial operation | Exact original Run/database, intent/order/fill/fee/close identities and captured callback leases | Actual financial closure; UI selection or Stop does not redirect or discard it |
| Audit | Original Run's immutable snapshot/compact decisions and physical-clock persistence context | Separate Complete/Failed status and bounded cleanup; does not dispose shared actors/NATS |

Provider pools for different private databases may be distinct even though their application owner is resident. Retire only that Run's exact provider pool keys after its financial/audit readers and writers join. Never clear all pools or dispose shared NATS to admit another Run. Preserve private databases/evidence required by the existing retention policy; do not drop pending or unknown financial ownership.

## 3. Startup

1. Load the saved configuration and prepared source/history. Reuse its clean financial seed; explicit setup prepares it once through existing financial code when required, then freezes it. No completed trading Run becomes a seed.
2. Prepare/load the application NATS group once. Start the real financial service graph and exact actor population once against its owned bootstrap context. This is not a strategy trade or an ordinary case Run.
3. Keep immutable definitions, policies and prepared inputs resident. Cache mutable financial information under its explicit Run ownership when a Run is admitted.
4. Enforce current-package financial admission and Recovery Pending requirements. Expose Ready only when the actual selected runtime is ready; component builds/tests alone do not establish financial readiness.

Startup funding/schema/configuration work is reused. A fresh snapshot copies the resulting financial starting data; it does not call those authoring APIs again.

## 4. Each Run

1. Select resident prepared inputs and admit one replay under existing control ownership.
2. Copy the frozen clean financial database to a new owned private Run database. Bind that target and fresh in-memory trading state without rebuilding actors, connections or configuration. Independent comparison starts from the saved opening capital. Carry-forward/compounding requires an explicit group setting and is not inferred from the last result.
3. Advance resident records in memory through the same C# workflow, risk, single actor, emulator matching and independent exits. Ordinary market processing performs no SQL, snapshot encoding/hashing, archive read or subprocess work.
4. Create/activate the Run's actual financial grant/ownership through normal durable financial transitions where required. Order/fill/fee/posting/reconciliation writes remain normal financial work. These transitions are not a global application/deployment reset.
5. Prove actual flatness, no pending orders/reservations, normal retirement and source join. Return financial completion independently of audit persistence. After remaining owners join, retire only Run state, scoped caches and its private data-access lifetime.

Run performs **no WebApplication/container construction, service registration, actor startup/reset/shutdown, NATS account/stream/consumer reinitialization or HUP, baseline funding, configuration publication, history import or preparation**. The permitted private financial snapshot copy and genuine financial activation are measured openly before replay; neither is hidden in a first tick or relabelled as strategy latency.

## 5. Explicit state and asynchronous ownership

Resident services select the exact Run context at dispatch boundaries. Broker calls, messages, execution cells, logical timers, order/account observation processing, audit items and queued SQL work retain that original context until complete. A mutable global current-Run selection or inherited ambient scope alone is insufficient.

Every mutable account/source/strategy/cache value belongs to its Run. The actual submission actor keeps one physical worker while selecting Run-owned grant, exposure, consumed-source, identifier, buffer and clock state. Session disposal must not dispose that resident actor. Identifier pools are application-owned/prepared; refill only when required, asynchronously from strategy execution.

Private database selection supplies durable state isolation without changing trading/accounting algorithms or adding Run columns to the existing ledger schema. All normal SQL/read-model/append/outbox consumers must use the captured original database, including late financial and audit callbacks. A missing or released context fails explicitly; it cannot become permission to use another Run or the continuing-account default.

Preparation/decision/invalidation caches must also isolate Run state when contract/date or logical portfolio IDs repeat. Scope all frozen preparation families and requests; release only the completed Run's entries after its consumers join. Existing default/Development cache partitions remain intact.

Exits remain independent of new ITI strategy admission. Stop suppresses new entries but continues owned pending/open/close processing. No strategy replay, broker simulation replacement or full crash-recovery implementation is introduced. Existing pending/filled-close qualification retains its narrow scope.

## 6. Minimum remaining implementation order

1. **Completed:** inventory/source baseline and concrete repeated-initialization mapping; preservation targets recorded.
2. **Completed at component scope:** resident routing/clock/broker/observation/Paper state, actual executor state separation, identifier-pool reuse, cache partition/retirement, resource APIs and diagnostics. Builds/component tests are not lifecycle acceptance.
3. **Implemented and qualified at controlled Backtesting scope:** the ordinary Host/factory owns one resident graph/application NATS group, private financial snapshots and explicit Run database/state access. All eight cases retain the same 37 objects, infrastructure identities and lifecycle counters; cleanup releases Run-only ownership. No alternative actor graph or shared-ledger migration is added.
4. **Scoped financial lifecycle qualified:** all four strategies have actual short controlled profit/loss cases in the same Host, including Morning Bull, with fresh financial state, the same exact 37 actors and independently verified normal durable outcomes. This does not claim genuine morning financial/UI or full crash-recovery qualification.
5. **Partly qualified; remaining application gates Pending:** independent financial/broker/runtime/source readbacks and controlled current-run API/UI observation pass. Six normal saves and two verified external archives preserve results; the cold export fix is implemented/tested/loaded. Controlled UI-launched profit and prospective receipt correlation/exponential exit evidence now pass. Genuine financial/UI completion remains blocked by its retained failed run, with source correction staged; broader policy and Development qualification remain pending.

The first acceptance milestone is Morning Bull profit plus repeat. Expand the existing loss/No Trade and remaining strategy coverage after this lifetime is proven, reusing unchanged algorithm evidence. Do not restart the full research corpus or add a broad financial-store rewrite.

## 7. Qualification

- Capture actual container/supervisor/37 actor/connection-owner identities at Ready and after both Runs. Include the executor used by submission, not a proxy. Construction/start/reset/disposal counts remain unchanged across Runs.
- Both private databases start from the same qualified clean financial seed, with different Run/source identities and no previous orders, positions or capacity. Verify normal fills, fees, balanced postings, cash, flatness and ownership retirement independently for each.
- Prove the same application NATS identity/namespace and no per-Run configuration reload or account/stream/consumer creation. Existing isolated qualification helper routes remain separate from ordinary resident execution.
- Delayed first-Run callbacks/audit use its original database/state and cannot mutate the repeat. Completion never disposes shared actors/NATS; cache/pool cleanup cannot affect another active or audit-owned Run.
- Measure startup, selected-data load, private snapshot copy, Run financial binding, first decision, replay, material completion and asynchronous audit separately. The prior 0.915s/1.250s observations included database **and NATS** provisioning; they are not an isolated snapshot-copy measurement or a new latency guarantee.
- Keep the existing 120-second bounded-case ceiling and declared memory bounds. It is a ceiling, not a speed target. Report actual warm performance and bound any retained private-data/provider resources.
- Existing controlled profit fixtures cover eight synthetic seconds and nine ES trades, not a full 90-minute morning. Do not upgrade earlier/component evidence to an actual financial or UI pass.

Current acceptance is the scoped eight-case financial/same-object proof recorded above, not the superseded 2/5 component checkpoint or a full application completion claim. The original eight cases were API-launched and UI-observed; the later controlled UI profit proves its prospective correlation/exponential-reason scope. Genuine financial/UI completion remains blocked by retained failed ownership; broader policy and Development gates remain pending. The later Control-only Backtesting restart does not replace the original eight-run identity evidence. Development stays stopped and DR1/SB1/V33/V8 remain preserved.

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