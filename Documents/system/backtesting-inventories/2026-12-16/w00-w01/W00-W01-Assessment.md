# W00 / W01 assessment — 16 December 2026

Status: **W00 inventory completed; reference acceptance blocked. W01 static assessment completed; compatibility qualification blocked.** Testing remains stopped. No builds, application startup, database writes or application code changes were performed.

## Reference baseline

The source candidate is main at `5f41cce587fab9de6b7c5f20750502bebcf20ccf` (tree `c96da26f5ef4861fdcd5c906e81495a135c0042f`). It is not an accepted development runtime baseline. There are 43 pre-existing non-documentation changes; none were adopted, reverted or modified. The development API is not running. The existing idle Backtesting controller and its UI were left alone.

The installed development API set carries an older commit stamp and has verified PDB source mismatches in Core, Trade and Portfolio, including the already-tracked `EsDailyExecutionModel.cs`. The Backtesting worker's represented shared source documents match current working bytes, including the rejected readiness masking, while its RunHost predates the console-wiring change. The new console composition source is not represented in that package's PDB. Local build output is a third artifact set. None of these sets can be silently mixed or declared the accepted reference. PDB checks cover represented compilation units, not full package/source completeness.

[Reference identity](reference-baseline.json), [artifact summary](artifact-summary.json), [full binary/PDB hashes](artifact-and-pdb-inventory.json), [configuration comparison](configuration-parity.json).

## Existing work disposition

Group membership can overlap; the file-level manifest is authoritative.

| Group | Files |
| --- | ---: |
| BOUNDED-EXECUTION-HISTORY | 5 |
| FINANCIAL-RECOVERY | 9 |
| HARNESS-UI-GATE | 1 |
| HARNESS-UI-PARITY-WIP | 19 |
| INTERRUPTED-SUITE-PRESERVATION | 3 |
| REJECTED-READINESS-MASK | 3 |
| SHARED-PRESENTATION-INFRASTRUCTURE | 4 |

Financial recovery, bounded execution history and interrupted-suite resume work remain preserved for separate reference review. UI and replay work remain pending. The readiness-to-NoTrade branch in `FailRegimeDiscovery.cs`, its reason text and its regression test are explicitly rejected for adoption: missing configuration must remain visible. Mixed files need hunk-level disposition during implementation. This assessment makes no edits to those files.

[All 43 file hashes and proposed dispositions](work-disposition.json).

## Compatibility blockers

| ID | Blocker | Confirmed evidence or remaining limitation |
| --- | --- | --- |
| BASE-01 | Reference source and packages disagree | Development API shared binaries differ from current source, including tracked EsDailyExecutionModel.cs. Backtesting shared binaries match represented current documents, but RunHost differs at ReplayApplicationHost.cs and the new console helper is absent from its PDB. Working source includes rejected readiness masking. |
| BLOCK-01 | Development composition and assignment parity | Environment-gated startup/default provisioning and workflow assignment services differ in Backtesting. JSON-layer flags alone do not reproduce normal startup. |
| BLOCK-02 | Required input preparation is excluded | Analysis publishing remains enabled while replay scope excludes WorkflowInputPreparationService and the normal regime-discovery pipeline. Readiness masking changes ConfigurationUnavailable into NoTrade. |
| BLOCK-03 | UI transport and definitive end states are unqualified | Current source contains unpublished console composition; existing UI proof failed. Generic evidence acceptance is not proof of single-actor order submission. Snapshot/follow cursor and graph transport coverage are not proven. |
| BLOCK-04 | Market-data contract and history coverage are reduced | Replay is ES/Daily-only; normal required-contract set includes ES and two VX contracts. Unsupported generated methods throw NoCoverage; overrides can still restrict contracts, dates and owners. Synthetic VX chart companion is not analytical VX coverage. |
| BLOCK-05 | Clock and effect closure has not been demonstrated | Replay excludes normal services; remaining enabled timers/jobs/effects need ownership and clock review. Development default provisioning uses DateTime.UtcNow. Workflow input preparation already has replay-clock scheduling support. |
| BLOCK-06 | Effective configuration and dependency closure remain unresolved | 716 lexical registration candidates are not a resolved runtime graph. Process environment/provider layers and published database policy versions/assignments were not exported. Conditional/dynamic registrations and full native API closure remain unverified. |

The main configuration failure is explained by the current composition: analysis updates remain enabled, but the replay scope excludes normal workflow input preparation and regime-discovery processing. Populating a case requires both source data and the effective published profiles/generation/assignment that make that data usable. Renaming that failure No Trade does not fix preparation.

The harness already has useful seams: a run-owned clock, seed archives, session/subscription/composition owners and replay-aware scheduling in workflow input preparation. These should be evaluated before proposing any development strategy change. This assessment establishes no necessity or authorization to modify shared application behavior.

[Blocker ledger with closure criteria and source hashes](blocker-ledger.json), [dependency registry](dependency-registry.json), [initial required inputs](required-inputs.json).

## Coverage and evidence limits

The source scan records 1,751 C# files, 716 registration candidates, 169 environment/configuration conditions and 227 possible effects. Registrations and effects are lexical candidates, not an instantiated graph; scan scope and unresolved conditional/dynamic closure are explicit. The application-services facade has 33 declarations; 19 names have concrete overrides and 14 do not. The additional host-services matrix inventories seed/history/preparation/recovery entry points and the option-cache property. An override is not proof of supported semantics, date/contract coverage or overload completeness.

The six-month history guard is not a policy-specific warmup proof: the recorded 133 sessions alone do not establish Daily EMA200 or all Weekly/Monthly requirements. A shifted synthetic VX chart archive cannot establish normal analytical VX coverage.

The full artifact inventory also contains missing-source and external/generated PDB documents. These are explicitly unverified; successful checks on selected application assemblies do not establish correspondence for every dependency. See per-artifact status counts in the summary.

The previous eight-case results remain historical financial-lifecycle evidence. The later UI attempt recorded one approved row and five parameter-readiness stops, and failed UI qualification. No new acceptance is claimed and no test was rerun.

[API matrix](api-capability-matrix.json), [host API matrix](host-api-capability-matrix.json), [registrations](static-registration-inventory.json), [environment/effects](environment-and-effect-surfaces.json), [preserved evidence](existing-evidence-inventory.json).

## Next implementation gates

1. Resolve source/hunk dispositions and choose one attributable development reference; preserve original packages and evidence. Export effective configuration and published policy/assignment identities through a read-only route when available.
2. Complete the demand-linked service/API/timer/effect registry. Keep unknown capabilities blocked; classify which existing host seams satisfy normal behavior and raise any unavoidable development-code compatibility issue separately.
3. Use that closure for W02 provisional schemas and W04/W05 adapters. Do not advance runtime gates, launch the application or resume testing on the strength of this static assessment.

Neither W00 nor W01 is marked Ready. No application code change, deployment or test restart follows from this report.
