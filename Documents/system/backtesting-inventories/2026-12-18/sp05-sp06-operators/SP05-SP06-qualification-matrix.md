# SP05 / SP06 component qualification matrix

Current source passed **111/111** full SnapshotOperators checks (16 seconds), plus **9/9** existing EsDailyCalculationsTests (102 milliseconds). Receipts: `test-results/sp05-sp06-final-operators.trx` and `test-results/sp05-legacy-pure-math.trx`. `SP05-SP06-component-evidence.json` records 51 source hashes, 239 observed test-package file hashes and receipt hashes. The package inventory is an observed component output, not the immutable SP11a bootstrap manifest.

Scope: isolated candidate C# decision operators and process-local one-shot ownership. Development/full lifecycle tests remain stopped; no broker, host, history rebuild or database action was run by this agent. DR1/SB1 were not edited. Root retains package-close authority.

| Plan/spec requirement | Exact implementation / qualified coverage |
|---|---|
| SP05 RUN-02/04 shared five operators | Actual shared ingress -> unconditional four capture -> same C# workflow -> twenty real terminal results, actual Market/group/Composition/Risk; independent expected opening price checked only after output |
| STR-MB Q40/Q80/Q60 | Original shared predicates: inclusive Q40, strict joint Q80, strict downside Q60. Seven fraction boundaries, joint excess and missing-irrelevant-path cases |
| STR-MB minimal reads | Joint Q80 exclusion does not load Q40/downside; nonexcess VWAP does not load return; below-Q40 ATR does not load efficiency; .25/before-first15 paths do not load downside/Q60. No defaults supplied to old full helper |
| STR-MB first-event rules | Later native ordinal, exact same-ordinal decimal entry, extension precedence, earlier chosen crossing missed, missing guard unavailable |
| STR-MBE | Below/equal/above ATR10, missing ATR at crossing closes, no guard/H2 inputs, typed 2000-dollar drawdown geometry; no invented fixed profit target |
| STR-AFBF | Up wave / short order, original extension source, exact raw midpoint and separately floored executable midpoint, upward-rounded actual-fill full-T trail |
| STR-AFBE | Fixed15 Down extension, original first event cannot reset at second window, adjacent window boundary is eligible, final end excluded, actual-fill-minus7.5 offset with no fake fill |
| STR-H2 | Original shared continuation/fade predicates; below/equal/above .1/.5 efficiency boundaries. Declared fallback distinct from missing history. Severity below .5 skips activity/efficiency; activity below1 skips efficiency; missing active efficiency remains unavailable/missed |
| Regime applicability | All4 targets start-inclusive/end-exclusive based on original signal time rather than received time; original DC EMA/wave/RTH only |
| Market ownership | Twelve actual adapter checks retain minimal v3 source/calendar/cohort/data-quality behavior; final feed restriction once here, no repeated DC EMA/ATR10/spread/depth/blackout gate |
| Composition baseline | Four-target typed instructions, exact signed-debit midpoint-to-natural and floor-twice callback ordering, native trail binary64 epsilon, five outer/variant constraint parity cases |
| Risk | Twelve actual pure-risk cases cover one contract, exact published policy/funding, allocation capital separate from actual margin, every required scope/current usage, missing authority and frozen protection |
| DEC/RESUL | Legal tuples and actual previous-result identities/hashes; Regime actual/required checks; economic guard/event/ATR/pressure checks; explicit NotPerformed on unused branches. Bare decimals are never fed to integer-only canonical JSON projection |
| GRP fixed4 proof resolution | Known exclusions distinct from potential unknowns, missing peers at deadline, known context conflict, irrelevant missing context on excluded peer does not block |
| GRP final-only ownership | RejectSimultaneous.v1; concurrent same-wave groups yield exactly one claim; no arrival priority/provisional Selected |
| CON waiting/closure | Waiting does not consume; guard/missed/conflict/unknown-at-crossing closes; policy/window changes do not reopen stable opportunity identity |
| Bounded cancellation/capacity | Monotonic once-mapped explicit group deadline; cancellation/disposal; bounded claim store never evicts earlier consumption to reopen |
| Duplicate/late immutability | Duplicate canonical result reused; conflicting assessment rejected; late conflict cannot overwrite final Selected |
| Recovery scope | Committed consumption hydration imports evidence only, cannot execute or reopen. Concrete source/WAL delivery provenance belongs to unchanged SP03 proof |
| Original helper compatibility | Existing EsDailyCalculationsTests pass all9, including old full-input validation/fallback and pinned economics after shared phased extraction |

## Exact remaining gates

1. **Root current Core qualification:** new normal AddEsDailySnapshotWorkflow DI/factory/dispatcher fixture must pass with all actual operators and the grant-free nonexecuting envelope collector. The decision-profile test constructs no producer, grant, exposure observation or financial owner.
2. **SP07 actual financial adapter:** four controlled producer/owner tests must pass, including exact collected envelope byte/TechnicalDecisionId preservation, current owner policy arithmetic, tightened-stop rejection, all-prior result hashes and zero premature business IDs. These are separate from grant-free decision-profile proof.
3. **SP04/SP16 genuine input ownership:** precise query-owned LastTradingUtc source-to-composer tests, actual effective policy/history/calendar/source/protection capability exports and genuine feed qualification remain separately owned. Synthetic immutable fixtures do not prove those producers.
4. **SP09b/SP11a before SP10:** manifest-backed physical/resource/profile/effect enforcement and exact immutable consumed controller/worker/dependency package are mandatory. The component outputs above do not substitute for their enforcing-owner receipts.
5. **SP10 integrated decision/sequence:** isolated event/query/read-model truth, actual profile/worker invocation, fresh-state sequences/prepared-data reuse and independent no-financial-effects evidence on that frozen bootstrap. Component twenty-result tests are not integrated host/SQL acceptance.
6. **SP12/SP13:** actual fill monitoring, financial durability/recovery and all profitable/loss full lifecycles remain unqualified and stopped. The envelope contains protection instructions; it is not a fill-monitor implementation.

Entry agent owns explicit SnapshotRuntimeProfileBinding/SnapshotSelectionLeaseOwner with declared finite deadlines/capacities and attempt hard-deadline/cleanup cap. Supplied profiles reject insufficient four-target fan-out. The Core shared factory supplies no default deadline or financial permission; unbound Selection is ConfigurationUnavailable. Root decides whether these qualified component exits close SP05/SP06 while later integrated gates remain open.
