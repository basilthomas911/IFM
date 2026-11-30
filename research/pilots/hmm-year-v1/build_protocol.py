"""Freeze research metadata only. Never reads labels, prices, fit or validation results."""
import collections
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
PARENT = ROOT / '.test-results/hmm-indicator-year-v1/qualified-manifest.json'
LEDGER = PARENT.with_name('qualification-ledger.json')

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def write(name, value):
    target = HERE / name
    if target.exists():
        raise RuntimeError(f'Immutable freeze already exists: {target}')
    target.write_text(json.dumps(value, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')

def role(date):
    if date <= '2026-04-30': return 'HmmTraining'
    if date <= '2026-06-30': return 'HeadTraining'
    if date <= '2026-08-31': return 'Tune'
    return 'Validation'

assert sha(PARENT) == 'e6773f8a35e806dd5315a3a5079883947175d1ec60d6637196b427f7243d57b1'
parent = json.loads(PARENT.read_text(encoding='utf-8-sig'))
assert parent['QualificationLedgerSha256'] == sha(LEDGER)
sessions = [dict(s, Role=role(s['Date'])) for s in parent['Sessions']]
assert len(sessions) == 239 and len({s['Date'] for s in sessions}) == 239
counts = dict(collections.Counter(s['Role'] for s in sessions))
evidence = {}
for path in [PARENT, LEDGER, ROOT/'research/pilots/indicator-year-v1/manifest.json',
             ROOT/'research/pilots/indicator-year-v1/freeze.json',
             ROOT/'research/pilots/indicator-year-v1/compatibility.json',
             ROOT/'research/pilots/indicator-year-v1/inventory.json',
             ROOT/'research/pilots/indicator-year-v1/gap-diagnostics.json',
             ROOT/'research/pilots/indicator-year-v1/timestamp-gap-diagnostics.json',
             ROOT/'research/FuturesItiHmm.Replay.Runner/DynamicPilot.cs',
             *sorted((ROOT/'research/FuturesItiHmm').glob('*.cs')),
             *sorted((ROOT/'research/FuturesItiHmm.Replay').glob('*.cs'))]:
    if path.exists(): evidence[path.relative_to(ROOT).as_posix()] = sha(path)
documents = []
for name, version in [('Design','0.14'),('Research-Specification','0.7'),('Research-Implementation-Plan','0.9')]:
    path = ROOT / f'Documents/system/Futures-ITI-Signal-HMM-{name}-v0.1.md'
    documents.append(dict(Path=path.relative_to(ROOT).as_posix(),Version=version,Sha256=sha(path)))

manifest = dict(parent)
manifest.update(Schema='HmmYear/v1', Sessions=sessions, Counts=counts,
    ParentQualifiedManifest=str(PARENT), ParentQualifiedManifestSha256=sha(PARENT),
    OriginalSessionRole={s['Date']:s['Role'] for s in parent['Sessions']},
    SplitPolicy={'HmmTraining':['2025-11-03','2026-04-30'], 'HeadTraining':['2026-05-01','2026-06-30'],
                 'Tune':['2026-07-01','2026-08-31'], 'Validation':['2026-09-01','2026-10-30']},
    SelectionPolicy='HMM transforms/EM/occupancy use HmmTraining only. Head transforms/weights use HeadTraining only. Each family lambda selected on Tune only. Freeze before Validation; never refit on Tune/Validation.',
    ExposurePolicy='Reserved validation for this actual-HMM comparison. Archive has prior strategy exposure and September/October outcomes have already been inspected for other model comparisons. No pristine fresh or confirmatory unseen-data claim.',
    SourceRecordPolicy='Exact parent qualified session records except explicit Role reassignment; all original roles recorded. Source hashes, instruments, contracts, bounds, facades and qualification exclusions unchanged.',
    Documents=documents, EvidenceSha256=evidence)
write('manifest.json', manifest)
protocol = dict(Schema='HmmYearProtocol/v1',ResearchOnly=True,ManifestSha256=sha(HERE/'manifest.json'),Counts=counts,
    StateCount=3,Seeds=[11,29,47],Trainer=dict(MaximumIterations=200,StableIterations=5,RelativeTolerance=1e-6,MaximumObjectiveDecrease=1e-8,
    Selection='Converged seed with largest per-event training MAP objective; tie1e-10 smaller seed; no fallback if all fail.'),
    HmmDataPolicy='Only native accepted genuine events from HmmTraining; training-only D7 standardization; separate source session/contract/gap segments; masked missing dimensions; no bootstrap DC; never outcome labels.',
    NoMemory='Same selected HMM emissions and training standardizer; pi and each transition row equal omega_j=(sum training smoothed gamma_j+1)/(N+3). Omega uses HmmTraining only. Reset prior to omega at every genuine event; hold posterior between events.',
    Families={'GOnly':1,'GDirect':23,'GHMM':25,'GNoMemory':25},
    FairComparison='All families share identical structurally ready snapshots, outcomes and weights. GDirect/GHMM/GNoMemory share all 23 direct features; only the final two posterior coordinates differ/add. GOnly is the original pure geometry baseline, not the previous 8-feature EMA/ADX ablation.',
    Lambdas=[1e-6,1e-5,1e-4,.001,.01,.1,1,10],
    Selection='Per family: Tune score .5 initialDC Brier + .5 PhaseBalanced later Brier; tie1e-10 joint logloss then larger lambda. Do not select HMM seed using Tune/head/Validation. No family selection using Validation.',
    Clock='SnapshotClock/v2 + PhaseBalanced/v2; mandatory independent RealTick/v1 every ready unresolved source tick. Native event updates once; terminal event can update HMM but resolved wave not scored. Filtered alpha only, never smoothed forecast state.',
    Indicators='5-minute ATR14 and EMA20/50/200; 1-minute ADX/DI. Completed-bar availability SimulatedClosePlusOneSecond. No future bars. Report warmup/readiness losses.',
    ResetPolicy='Reset HMM per source session/contract/gap segment, not each wave. Prior-event context is from accepted events in current segment only; initial interarrival zero. Carry accepted pre-open events causally within session. Do not carry state over split/session boundaries.',
    OutcomePolicy='Preserve core native first-extension asymmetry and exact ratchet stop; genuineDC threshold locked from ATR. Terminal source ordering and censoring unchanged. No labels enter HMM fitting or state standardization.',
    Evaluation=['Joint DC/phase-later Brier and stable finite-logit logloss','Separate unit-weight RealTick/v1 Brier/logloss/calibration',
    '10 fixed calibration bins with counts/ECE; missing bins explicit','Paired gains GHMM versus GDirect and versus GNoMemory; descriptive whole-session bootstrap2000 seed20261129',
    'Per-wave probability min/max/range and dynamic-usefulness median-range<=.01 flag','Pure EMA bull/bear/mixed and six stack orderings; distinguish ADX-conditioned context; wave direction and both observed outcomes',
    'TargetNear/StopNear/BothNear/Interior support, distance and event-age panels; full-wave target-first/stop-first examples selected deterministically without favorable-result search',
    'Training/tuning/validation role coverage, source ticks/events/waves/readiness/censoring; no silent exclusions'],
    ConclusionPolicy='Descriptive research replication on reused archive. Do not claim fresh RepeatableGain certification from a single split. Report lack of gain, low support and uncertainty honestly; do not force probabilities to increase or optimize validation results.',
    FreezePolicy='Pin source protocol before event extraction. Pin selected HMM/omega before head snapshots; pin all four selected head artifacts and data/code hashes before Validation evaluation. Any structural blocker stops or is logged explicitly; no date/seed/grid amendment after results.',
    PriorExclusions='Carry parent calendar exclusion GoodFriday2026-04-03 plus18 outcome-blind strict-replay failures unchanged; no new outcome-based qualification. Empty trade minute does not by itself establish corrupted provider data.',
    Documents=documents,EvidenceSha256=evidence)
write('protocol.json', protocol)
write('freeze.json',dict(Schema='HmmYearMetadataFreeze/v1',ManifestSha256=sha(HERE/'manifest.json'),ProtocolSha256=sha(HERE/'protocol.json'),
    ParentQualifiedManifestSha256=sha(PARENT),QualificationLedgerSha256=sha(LEDGER),Counts=counts,
    FreezeStage='Before actual-HMM event extraction/training; prior archive model validation exposure explicitly acknowledged.'))
print(json.dumps(dict(Counts=counts,ManifestSha256=sha(HERE/'manifest.json'),ProtocolSha256=sha(HERE/'protocol.json'))))
