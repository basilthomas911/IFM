"""Offline tamper/semantic verifier. Produces no trust approval and never connects to PostgreSQL."""
import importlib.util,json,pathlib,hashlib
ROOT=pathlib.Path(__file__).resolve().parents[2]
OUT=ROOT/'.artifacts/w04/closure/startup-subjects-v1'
spec=importlib.util.spec_from_file_location('startup_audit',pathlib.Path(__file__).with_name('Audit-StartupSubjectClosure.py'));audit=importlib.util.module_from_spec(spec);spec.loader.exec_module(audit)
def verify_pin(pin):
    path=pathlib.Path(pin['Path'])
    if path.stat().st_size!=pin['Bytes'] or audit.sha(path)!=pin['Sha256']:raise ValueError('Pinned original changed: '+str(path))
def main():
    index=audit.read(OUT/'startup-subject-index-v1.json');preservation=audit.read(OUT/'original-preservation-after-audit.json')
    if not preservation['ExactRosterUnchanged'] or not preservation['AllSourceFileHashesAndMetadataUnchanged'] or preservation['OriginalPostmasterPidPresent'] or preservation['AuditPostmasterPidPresent'] or not preservation['NativeBinaryMatchesRetainedPackage']:raise ValueError('Original preservation/clean stop not qualified')
    roles=[];seen=set()
    for row in index['Rows']:
        verify_pin(row['Evidence']);subject=audit.read(row['Evidence']['Path']);identity=(subject['RunId'],subject['Generation'])
        if identity in seen or subject['TrustedDispositionApproved'] or subject['ClosureQualified']:raise ValueError('Duplicate subject or unauthorized trust mutation')
        seen.add(identity)
        for pin in subject['Originals']+subject['SharedProofs']:verify_pin(pin)
        originals=subject['Originals'];raw=next(p for p in originals if p['Path'].endswith('-v3-financial-originals.json'));sql=audit.read(raw['Path'])
        ledger_pin=next((p for p in originals if p['Path'].endswith('emulator-ledger.json')),None);ledger=audit.read(ledger_pin['Path']) if ledger_pin else None
        actual=audit.financial_facts(sql,ledger)
        if actual!=subject['Financial'] or subject['InputBindingErrors']:raise ValueError('Owning financial facts/bindings differ')
        eligible=subject['OwnedWriters']['PhysicallyRetiredVerified'] and actual['NoMaterialFinancialEffectsObserved'] and actual['NoOutstandingObligationsObserved']
        if eligible!=subject['ReadOnlyResolutionEligible']:raise ValueError('Eligibility did not follow source evidence')
        roles.append(dict(RunId=identity[0],Generation=identity[1],OperationId=subject['OperationId'],RequestSha256=subject['RequestSha256'],SubjectEvidence=row['Evidence'],
            FinancialReconciliation=dict(Verified=eligible,State='NoMaterialFinancialEffects' if eligible else 'KnownFundingAndPendingStandingGrant',OpeningCashUsd=actual['LedgerCashUsd'],
                PendingEncumbrances=len(actual['PendingFinancialEncumbrances']),NonzeroCapacityScopes=len(actual['HeldWorkingPositionCapacityRows'])),
            WriterJoin=dict(Verified=subject['OwnedWriters']['PhysicallyRetiredVerified'],Basis='Exact original PID/start observations plus isolated runtime retirement; historical failed startup is not relabeled a graceful successful run'),
            PendingDisposition=dict(Verified=actual['NoOutstandingObligationsObserved'],PendingFinancialEncumbrances=actual['PendingFinancialEncumbrances'],BrokerPendingOperations=actual['BrokerPendingOperations']),
            OriginalPreservation=dict(Verified=True,OriginalPreservationProof=audit.pin(OUT/'original-preservation-after-audit.json'),NoPayloadTruncation=True,
                Scope='Full protected SQL financial rows; command/event payload SHA256 headers linked to intact original PG source and complete pre-start source/destination per-file snapshot'),
            ReadOnlyResolutionEligible=eligible,TrustedDispositionApproved=False,ClosureQualified=False))
    if len(seen)!=16:raise ValueError('Exact sixteen-subject coverage required')
    result=dict(Schema='IFM.StartupSubjectFourRoleVerification.v2',VerifiedSubjects=16,ReadOnlyResolutionEligible=sum(r['ReadOnlyResolutionEligible'] for r in roles),
        PendingDispositionRequired=sum(not r['PendingDisposition']['Verified'] for r in roles),TrustApproved=0,ClosureQualified=0,
        AuditVerifier=audit.pin(pathlib.Path(__file__)),EvidenceConstructor=audit.pin(pathlib.Path(__file__).with_name('Audit-StartupSubjectClosure.py')),Rows=roles)
    path=OUT/'startup-subject-four-role-verification-v2.json'
    if path.exists():raise ValueError('New immutable verification output required')
    path.write_text(json.dumps(result,indent=2));print(json.dumps({k:v for k,v in result.items() if k not in ('Rows','AuditVerifier','EvidenceConstructor')}))
if __name__=='__main__':main()
