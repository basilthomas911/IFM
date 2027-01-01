# SP02 contract qualification and handoff

Status: **SP02 contract scope implemented and qualified; application/runtime not qualified.**

Three subagents implemented contracts/schemas, canonical encoding, and independent fixtures/source mappings. Root integrated and reviewed their work and ran focused qualification. Development and full lifecycle tests stayed stopped. No database access, broker effects, history preparation, deployment or strategy replay occurred.

## Source boundary

Implementation is isolated at `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm`. It starts from the exact 19,378-file `SB1-a91d0deec37c` source set. All original baseline files remain byte-identical; the implementation adds the files recorded in [source-delta-manifest.json](source-delta-manifest.json). The existing Trade contracts assembly owns the new types; no alternate strategy evaluator, new runtime registration or application startup path was added.

[qualification.json](qualification.json) pins the source delta, actual shared-contract/test DLLs and PDBs, tools and final test receipt. These artifacts are contract qualification outputs, not a replacement for SB1's fourteen-role package set. Future consuming applications must be rebuilt and qualified under the planned packaging gates.

The fresh [preservation audit](preservation-verification.json) passed all **42,027** original source/package entries: SB1 source19,378/package1,965, DR1 source18,293/package1,161, main pending source62 and old candidate pending source1,168. DR1 and SB1 remain frozen.

## Delivered contracts

- Immutable, status-bearing facts and explicit Morning Bull, Morning Bear, Afternoon Bull Fade and Afternoon Bear Extension payloads, retaining original numeric types, source cuts, receipt evidence and missing/raw diagnostics.
- Snapshot/command/result, candidate/group, preparation, five event payloads and snapshot-case contracts; twelve closed Draft 2020-12 entry schemas and a versioned field catalog.
- Source mappings for all fourteen inventory blocks and 325 declared fact fields, including exact source locations, cuts, consumers and unresolved producer requirements. This is the aggregate contract catalog across all strategies and evidence sections, not 325 per-signal strategy checks.
- Explicit resolved cost, risk, funding, quantity, construction, pricing and rounding settings. Missing settings remain missing, without economic defaults or hidden configuration reads being implemented.
- `EsDailyCanonical.v1`, opaque deterministic identities and lossless JSON; explicit transport limits, strict UTF-8/duplicate/version/identity/hash handling and immutable extension retention. Missing fields normalize only to structural absence. Original float bits, decimal money, exact nanoseconds and signed zero remain distinct.
- Structural five-operator result compatibility, terminal-slot legality and truthful Actor/Controller recording. Five positive decisions mean RiskApproved; they do not imply Submitted, Filled or Closed.

Public artifacts and usage notes are under the implementation checkout's `tools/backtesting/schemas/es-daily-snapshot/v1/README.md` and `tools/backtesting/fixtures/es-daily-snapshot/v1/README.md`. External snapshot transport uses `EsDailySnapshotWire`; low-level DTO serialization alone is not an untrusted-input boundary.

## Independent Morning Bull profit recipe

Opening snapshots, future chronological scenario and expected assertions are separate files. The original oracle and its research/input evidence remain unchanged. Original quote/record identities, guard cutoffs and expected economics are pinned; additional DC/indicator/history/configuration facts are explicitly **SyntheticControlled**, with their derivation and remaining authentic-producer gaps documented.

The independently calculated expectation is Buy1@6002.25, close1@6010.25, gross $400, fees $2, net **$398**, cash $50,000 to $50,398, flat at completion. Future quotes, fills, exit observations and P&L are absent from opening facts. No expected result is injected into operator or financial records.

All four fully normalized opening snapshots have independent Python-generated canonical bytes, hashes and identities. Their exact bytes/hashes survive actual C# DTO persistence and strict wire loading. This qualifies the input representation and independent expectation, **not** an executed profitable workflow. Complete normal policy/catalog/preparation binding and actual shared operator, single-actor, fill, accounting and durability proof remain future gates; explicit NotCaptured fields cannot be silently treated as ready.

## Verification

| Check | Result |
|---|---|
| Actual shared contracts assembly + focused xUnit project | 21 passed; 0 failed/skipped |
| JSON schema documents | 12 valid |
| Snapshot schema positive/negative cases | 19 passed |
| Independent operator/status/decision/recorder matrix | 770 combinations passed |
| Independent canonical/identity/full-snapshot vectors | 18 / 4 / 4 passed |
| Independent below/equal/above numeric input vectors | 27 passed; original binary64 bits/order preserved |
| Independent temporal separation and financial arithmetic | Passed; $398 expectation |
| Source mappings | All 325 fact fields / fourteen blocks covered; referenced files exist |
| Frozen source/packages | 42,027 entries passed; no original baseline modifications |

The boundary vectors qualify serialization fidelity; they do not claim that new shared strategy evaluators already implement or pass those comparisons. No live or lifecycle suite was run. Detailed schema results are in [schema-verification.json](schema-verification.json); the final TRX is pinned in qualification.json and retained under the implementation checkout's `.artifacts/sp02/test-results/`.

## Next work

SP03 implements unconditional source capture and one shared entry route: exact first-crossing/extension retention, causative trigger cuts and original typed publication evidence, without a session-owner Accepted prerequisite. The named SP01 adapter/data blockers remain assigned to SP03–SP17; contracts do not close producer/runtime compatibility.

SP04 preparation, SP05 operator refactoring, SP06 arbitration, SP07 pre-financial handoff isolation, SP08 event/PostgreSQL integration and SP09 owned case/clock/supervision work can proceed only under their dependencies. Supplied-snapshot decision integration still requires SP10/SP11a. Actual Morning Bull profit lifecycle and financial durability remain SP12/SP13. No later package was started by this checkpoint.
