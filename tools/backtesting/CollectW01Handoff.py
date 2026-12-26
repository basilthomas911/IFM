"""Read-only W01 identity capture. Never builds, starts, resets or promotes an application."""
import concurrent.futures
import datetime
import hashlib
import json
import pathlib
import subprocess

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT = ROOT / 'Documents/system/backtesting-inventories/2026-12-17/w01-w02'
EVIDENCE = ROOT / '.artifacts/blocker-resolution/evidence'
DR1 = pathlib.Path('C:/Users/basil/.codex/worktrees/ifm-dr1/ifm')
ORIGINAL = pathlib.Path('C:/repos/IFM')
DR1_CAPTURE = ORIGINAL / 'Documents/system/backtesting-inventories/2026-12-16/dr1-materialization'

def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def sha(path):
    digest = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(4 * 1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()

def identity(path, role=None):
    result = dict(Path=str(path), Bytes=path.stat().st_size, Sha256=sha(path))
    if role:
        result['Role'] = role
    return result

def write(name, value):
    path = OUT / name
    path.write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')
    return identity(path)

def git(*args):
    return subprocess.check_output(['git', '-C', str(ROOT), *args])

def excluded(path):
    return (path.startswith(('Documents/', 'docs/', 'outputs/', '.artifacts/',
                             'TomasAI.IFM.Application.Backtesting.CaseContracts',
                             'tools/backtesting/CaseContracts', 'tools/backtesting/schemas/'))
            or path == 'tools/backtesting/CollectW01Handoff.py'
            or '/bin/' in path or '/obj/' in path)

OUT.mkdir(parents=True, exist_ok=True)
preservation = read(EVIDENCE / 'preservation.json')
assert preservation['Preserved'], 'Run the existing read-only preservation verifier first'
startup = EVIDENCE / 'daily-startup-qualified-v17'
controller = read(startup / 'startup-controller-qualification.json')
runtime = read(startup / 'runtime-capability-admission.json')
assert controller['ActualOwnedWorkerExited'] and controller['ExitCode'] == 0
assert controller['Shutdown']['OutstandingCausalWork'] == 0
assert runtime['Result']['Complete'] and not runtime['SemanticLifecycleQualified']
head = git('rev-parse', 'HEAD').decode().strip()
changes = set(git('diff', '--name-only', 'HEAD', '-z').decode().split('\0'))
changes.update(git('ls-files', '--others', '--exclude-standard', '-z').decode().split('\0'))
paths = sorted(path for path in changes if path and not excluded(path) and (ROOT / path).is_file())
def source_entry(path):
    item = identity(ROOT / path)
    item['Path'] = path
    item['Scope'] = ('OutsideDailyScopeRetainedUnpromoted' if 'options_source_fixture' in path
                     else 'CandidateOverlayCaptured_NotBlanketSourceAcceptance')
    return item
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
    source_rows = list(pool.map(source_entry, paths))
source = write('source-inventory.json', dict(Version=1, BaseCommit=head,
    Capture='Existing candidate modifications excluding new standalone W02 contracts and documentation',
    Acceptance='Identity inventory only; actual dependency acceptance is limited to the hashed qualified binary overlay',
    Files=source_rows))

package_rows = []
for role, folder in [('QualifiedRunHost', ROOT / 'TomasAI.IFM.Application.Backtesting.RunHost/bin/Debug/net11.0'),
                     ('QualifiedStartupDriver', ROOT / 'tools/BacktestingStartupQualification/bin/Debug/net11.0')]:
    assert folder.is_dir(), folder
    for path in sorted(folder.rglob('*')):
        if path.is_file():
            package_rows.append(identity(path, role))
case = ROOT / '.artifacts/blocker-resolution/prepared-data/morning-bull-daily-futures-v2-case-v13'
qualified_source = read(case / 'source.json')
native_items = [dict(**qualified_source[key], Role=key) for key in ('NativeLibrary', 'ReplayExecutable')]
for item in native_items:
    current = identity(pathlib.Path(item['Path']), item['Role'])
    assert current['Sha256'] == item['Sha256'], 'Native artifact drift'
    package_rows.append(current)
ui = pathlib.Path('E:/IFM/RustBuildCache/DR1-blockers-20261216/debug/examples/qualify_daily_futures_presentation.exe')
if ui.is_file():
    package_rows.append(identity(ui, 'FocusedNativePresentationProbe_NotFinalUiPackage'))
frozen = read(EVIDENCE / 'clockfix-daily-history-feature-binaries-before-v1.json')
for item in frozen['Files']:
    assert sha(pathlib.Path(item['Path'])) == item['Sha256'], 'Qualified feature assembly drift'
adapter_hashes = {item['Sha256'] for item in runtime['ActualAdapters']}
assert adapter_hashes <= {item['Sha256'] for item in package_rows}, 'Missing actual adapter binary'
package = write('package-inventory.json', dict(Version=1, Scope='Actual startup-consumed candidate artifact closure plus focused native UI probe',
    CompleteDevelopmentPackage=False, FinalCandidateFrozen=False, Promoted=False,
    Files=package_rows, ActualAdapters=runtime['ActualAdapters'], FrozenFeatureAssemblies=frozen['Files']))

preset = read(case / 'preset.json')
configuration = write('effective-configuration.json', dict(Version=1,
    Scope='Nonsecret actual qualified runtime selectors; no credentials or generated bindings are portable inputs',
    Workload='DailyFutures.v1', DefaultWorkload='FullTrading.v1', OptionsSelected=False,
    Effective=runtime['AppliedParameters']['EffectiveConfiguration'],
    ResolvedOptions=runtime['AppliedParameters']['ResolvedOptions'],
    IndicatorSeedAsOfUtc=preset['IndicatorSeedAsOfUtc'],
    IndicatorSeedAvailabilityContract=preset['IndicatorSeedAvailabilityContract'], Resources=preset['Resources'],
    ActualConfigurationReceiptSha256=runtime['AppliedParameters']['EffectiveConfigurationSha256'],
    QualifiedSource=identity(case / 'source.json'), QualifiedPreset=identity(case / 'preset.json'),
    IndependentProfile=identity(case / 'capability-profile.json'),
    BaselineConfigurationCapture=identity(DR1_CAPTURE / 'effective-configuration-summary.json')))
preserved = write('preservation.json', preservation)
reference = write('reference-baseline.json', dict(Version=1,
    ReferenceId='DR1.DailyFutures.DependencyOverlay.20261217.v1',
    Stage='W01.ContractsInventoried', AcceptanceScope='Qualified single-session Daily startup/Morning Bull compatibility',
    Authority='Explicit authorization to resolve seven blockers followed by W01 closure and W02 contracts',
    FrozenDr1=dict(Path=str(DR1), SourceCommit=preservation['BaselineHead'],
        PackageManifest=identity(DR1_CAPTURE / 'development-package-manifest.json'), Preserved=True),
    Candidate=dict(Path=str(ROOT), BaseCommit=head, SourceInventory=source, PackageInventory=package,
        Configuration=configuration, DependencyOverlayQualified=True,
        FullDevelopmentPackageAccepted=False, FinalCandidateFrozen=False, Promoted=False),
    ActualQualification=dict(RunId=controller['RunId'], Generation=controller['Generation'],
        ControllerReceipt=identity(startup / 'startup-controller-qualification.json'),
        RuntimeReceipt=identity(startup / 'runtime-capability-admission.json')),
    ScopeLimitations=['Options excluded by explicit workload policy',
        'Multi-session raw owner handoff unsupported and rejected',
        'No financial lifecycle acceptance', 'W13 exact package and dependency-version qualification pending'],
    Preservation=preserved))
write('capture-index.json', dict(Version=1, CapturedAtUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
    Files=[source, package, configuration, preserved, reference],
    BuildsRun=False, ServicesStarted=False, DevelopmentStarted=False, FullLifecyclesStarted=False))
print(json.dumps(dict(Output=str(OUT), SourceFiles=len(source_rows), PackageFiles=len(package_rows),
                      ReferenceSha256=reference['Sha256'], Preserved=True)))
