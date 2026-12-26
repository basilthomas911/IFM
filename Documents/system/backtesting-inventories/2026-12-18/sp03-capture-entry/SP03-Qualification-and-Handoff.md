# SP03 unconditional capture and shared entry

Status: **component scope qualified**. Progress: **4/20 work packages, 20%**. This is not bootstrap-package, live-feed, operator-economics or financial-lifecycle acceptance.

Work remains isolated in `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm`. DR1 and SB1 were preserved. The fresh preservation audit checked all 42,027 original source/package entries with no failed scopes. Development and full lifecycle tests stayed stopped; no financial submission was performed.

## Implemented behavior

- Genuine normalized ES/Daily ITI completion enters the shared route before enabled/assignment checks and unrelated UI, Market Outlook or VX-derived work. Missing business data does not prevent four target snapshots.
- Native views retain original source ordinals separately from session ordinals, exact DC/first-crossing/extension/replacement tuples and actual publication availability. Capture never substitutes a later mutable head. Evicted/conflicting views and incomplete prefixes remain explicitly unavailable.
- Only complete, continuously observed prefixes can assert NotObserved with a watermark. Legacy or gapped prefixes cannot invent first events or absence.
- Snapshot/source identity, original float bits, distinct trigger/publication identities and original timestamps survive the concrete producer/completion/wire path. Missing or unspecified clock interpretation stays explicit.
- One shared command-dispatch seam serves live and supplied inputs. Four bounded concurrent target operations permit peer-group resolution; there is no durable executable strategy queue or strategy retry.
- The separate accepted-session opening callback no longer starts a financial workflow. Existing position monitoring and already-durable financial recovery remain separate.
- Operational raw-input/WAL/startup recovery can continue rebuilding source and protection state, but carries non-executable provenance. Genuine intake and validated case-feed intake have distinct origins. Unknown or legacy provenance does not silently become live intent. Runtime permission is excluded from original command/WAL serialization and original-source fingerprints.

## Qualification

| Focused suite | Passed |
|---|---:|
| Snapshot contracts, source retention, capture, fan-out and common policy/auxiliary regressions | 52 |
| Actual Core technical scope, normalization, receiver, provenance and common binding regressions | 13 |
| Actual producer/WAL/event/completion provenance regressions | 7 |
| Actual session-command native-view retention regression | 1 |
| **Total** | **73** |

All have zero failures/skips. The native-owner regression caught and corrected a missing original-ordinal tag in the actual command hook. Core regressions caught and corrected an accidental preparation-service dependency: technical capture now resolves through pure memory views without calendar, history, broker or account services. Producer regressions closed the raw-recovery path that transient projector delivery alone did not fence.

[qualification.json](qualification.json) pins final source inputs and TRX receipts. Source copies are retained under `.artifacts/sp03/source-final`; the earlier working source receipt remains as intermediate evidence. Parallel SP04/SP05/SP06/SP08 drafts can be present in component assemblies; they are not qualified simply because these SP03 checks passed. No whole-application runtime package has been accepted.

The selected SB1 API configuration has `ResidentActorPilots:FuturesItiOrderedIntakeEnabled=True`. Its local ordered intake preserves genuine provenance. A legacy transport hop that strips ephemeral permission fails closed; it is not silently accepted as a qualified alternative. Actual installed source/publication coverage remains SP16 work.

## Remaining dependencies

SP04 must finish independent authorized preparation/configuration qualification; SP05 must complete the actual shared operators; SP06 must qualify arbitration/consumption; SP07 must enforce the pre-financial handoff boundary; SP08 must qualify persisted audit/read models. SP09–SP11 then own profile/control/bootstrap/runtime acceptance. The unbound SP05 consumer remains an explicit technical disposition, never a fabricated successful decision or financial effect.

Known genuine-source gaps, including complete native publication coverage and exact independent market/calibration provenance, remain assigned to their later qualification gates. Best-effort realtime evaluation, immutable snapshots and no operational strategy replay remain controlling.
