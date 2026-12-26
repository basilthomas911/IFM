"""Read-only subject/receipt consolidation. Grants no financial or launch authority."""
import datetime
import hashlib
import json
import pathlib
import sys
import xml.etree.ElementTree as ET

root = pathlib.Path(__file__).resolve().parents[2]
destination = (root / sys.argv[1]).resolve()
if not destination.is_relative_to(root / '.artifacts/w04/evidence') or destination.exists():
    raise SystemExit('New owned W04 evidence path required')

def read(path):
    return json.loads((root / path).read_text(encoding='utf-8-sig'))

def pin(path):
    path = pathlib.Path(path)
    absolute = path if path.is_absolute() else root / path
    with absolute.open('rb') as source:
        digest = hashlib.file_digest(source, 'sha256').hexdigest()
    return dict(path=str(path), bytes=absolute.stat().st_size,
                sha256=digest)

inventory_path = '.artifacts/w03/evidence/actual-legacy-inventory-v1.json'
assessment_path = '.artifacts/w03/evidence/actual-legacy-financial-material-assessment-v5.json'
startup_path = '.artifacts/w04/closure/startup-subjects-v1/startup-subject-index-v1.json'
role_path = '.artifacts/w04/closure/startup-subjects-v1/startup-subject-four-role-verification-v2.json'
inventory, assessment, startup, roles = map(read, [inventory_path, assessment_path, startup_path, role_path])
identity = ('operationId', 'runId', 'generation', 'requestSha256', 'originalPayloadSha256')
assert len(inventory['operations']) == len(assessment['rows']) == 144
assert {tuple(row[k] for k in identity) for row in inventory['operations']} == {
    tuple(row[k] for k in identity) for row in assessment['rows']}
assert not any(row['financialClosureQualified'] or row['trustGranted'] for row in assessment['rows'])
assert len(startup['Rows']) == len(roles['Rows']) == 16
startup_key = lambda row: tuple(row[k] for k in ('OperationId', 'RunId', 'Generation', 'RequestSha256'))
assert len({startup_key(row) for row in startup['Rows']}) == 16
assert {startup_key(row) for row in startup['Rows']} == {startup_key(row) for row in roles['Rows']}
assert {row['OperationId'] for row in startup['Rows']} <= {row['operationId'] for row in inventory['reservedOperations']}
assert not {row['RunId'] for row in startup['Rows']} & {row['runId'] for row in inventory['operations']}
assert startup['ClosureQualified'] == startup['TrustApproved'] == roles['TrustApproved'] == roles['ClosureQualified'] == 0
assert not any(row['ClosureQualified'] or row['TrustedDispositionApproved'] for row in roles['Rows'])
for row in startup['Rows']:
    expected = row['Evidence']
    actual = pin(expected['Path'])
    assert actual['bytes'] == expected['Bytes'] and actual['sha256'] == expected['Sha256']

tests = {}
test_paths = ['.artifacts/w04/evidence/w04-daily-file-bindings-v1.trx',
              '.artifacts/w04/evidence/w04-resource-authority-v2.trx',
              '.artifacts/w03/evidence/w03b-all-retained-normal-checkpoint-codec-v3.trx']
for path in test_paths:
    counters = ET.parse(root / path).find('.//{*}Counters')
    values = {key: int(counters.attrib[key]) for key in ('total', 'passed', 'failed', 'notExecuted')}
    assert values['total'] == values['passed'] and values['failed'] == values['notExecuted'] == 0
    tests[path] = values
assert [row['passed'] for row in tests.values()] == [32, 13, 4]
preservation_path = '.artifacts/w13/evidence/w04-reference-preservation-v1.json'
stopped_path = '.artifacts/w04/evidence/stopped-environment-v2.json'
assert read(preservation_path)['Preserved'] and read(stopped_path)['PreservedStoppedEnvironment']
assert not read(stopped_path)['NormalDevelopmentStarted'] and not read(stopped_path)['FullLifecycleStarted']
review_path = 'Documents/system/backtesting-inventories/2026-12-17/w04/legacy-closure-w04-independent-review-v2.json'
review = read(review_path)
assert review['acceptedSubjects'] == 144 and review['startupSubjects'] == 16
assert review['actualFinancialClosuresQualified'] == review['actualTrustedDispositions'] == 0
assert {startup_key(row) for row in startup['Rows']} == {
    (row['operationId'], row['runId'], row['generation'], row['requestSha256']) for row in review['perSubjectVerdicts']}
offline_log = '.artifacts/w04/evidence/startup-subject-closure-offline-regressions-v1.log'
log = (root / offline_log).read_text(encoding='utf-8-sig')
assert 'Ran 8 tests' in log and log.rstrip().endswith('OK')

paths = [inventory_path, assessment_path, startup_path, role_path, preservation_path, stopped_path,
         review_path,
         'Documents/system/backtesting-inventories/2026-12-17/w04/Legacy-Closure-and-W04-Final-Independent-Review.md',
         '.artifacts/w13/evidence/actual-legacy-compatibility-v1.json',
         '.artifacts/w04/evidence/startup-subject-closure-offline-regressions-v1.log',
         'tools/backtesting/Audit-StartupSubjectClosure.py',
         'tools/backtesting/Verify-StartupSubjectEvidence.py',
         '.artifacts/w03/evidence/legacy-financial-v5-delta-review-v1.json',
         '.artifacts/w04/evidence/resource-authority-independent-review-v2.json',
         'Documents/system/backtesting-inventories/2026-12-17/w04/w04-daily-binding-component-proof-v1.json',
         'Documents/system/backtesting-inventories/2026-12-17/w04/W03-Closure-Audit-and-W04-Progress.md',
         'tools/backtesting/Record-W04StoppedEnvironment.ps1', 'tools/backtesting/Record-W04Progress.py', *test_paths]
for project in ['TomasAI.IFM.Application.Backtesting.CaseResources',
                'TomasAI.IFM.Application.Backtesting.CaseResources.UnitTests']:
    paths += [path.relative_to(root).as_posix() for path in (root / project).iterdir()
              if path.suffix in ('.cs', '.csproj')]
report = dict(schema='IFM.Backtesting.W04ProgressAndLegacyVerification.v1',
              capturedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
              acceptedLegacySubjectsVerified=144, directStartupSubjectsVerified=16,
              archivedCheckpointPositiveSubjects=assessment['expandedRetainedArchiveAudit']['subjectsWithGenuineHashMatchedCheckpoint'],
              historicalSqlExportSubjects=assessment['expandedIndependentSqlArchiveDiscovery']['acceptedSubjectCount'],
              startupNoMaterialFinancialEffectCandidates=startup['ReadOnlyUnfundedResolutionEligible'],
              startupKnownGrantPending=startup['KnownFinancialGrantPending'],
              financialClosureQualified=0, trustedDispositionGranted=0,
              financialStateModified=False, normalDevelopmentStarted=False, fullLifecycleStarted=False,
              w04Status='StandaloneBindingAndResourceAuthorityFoundationVerified',
              w04Complete=False, actualResourceOwnerImplemented=False, bootstrapPackageReady=False,
              actualLegacyStartBlocked=True, focusedTests=tests, dr1AndHistoryPreserved=True,
              offlineStartupEvidenceRegressionsPassed=8,
              stoppedEnvironmentVerified=True,
              limits=['Evidence verification does not grant disposition trust.',
                      '15 startup candidates require independent four-role/admission review and exact resolution.',
                      'Historical closing financial source coverage remains incomplete.',
                      'No physical PG/NATS provisioner, application startup or financial lifecycle is qualified.'],
              files=[pin(path) for path in paths])
with destination.open('x', encoding='utf-8') as output:
    json.dump(report, output, indent=2)
    output.write('\n')
print(json.dumps({key: value for key, value in report.items() if key not in ('files', 'focusedTests')}, indent=2))
