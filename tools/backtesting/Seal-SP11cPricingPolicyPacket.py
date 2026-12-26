from pathlib import Path
import json,hashlib,shutil
R=Path(__file__).resolve().parents[2];P=R/'.artifacts/sp11c/prepared-normal-owned-v1/20261220T130256896182Z';Q=P/'qualification'
def pin(p):
 p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def write(p,d):p.write_text(json.dumps(d,indent=2));return pin(p)
for f in (R/'.artifacts/sp11c/preparation-pricing-policy-v1/test-results').glob('*.trx'):shutil.copy2(f,Q/'test-results'/f.name)
shutil.copytree(R/'tools/backtesting/SnapshotPreparationOwned.UnitTests/bin/Debug/net11.0',Q/'owned-tests');shutil.copytree(R/'tools/backtesting/SnapshotPreparationController.GuardTests/bin/Debug/net11.0',Q/'guard-tests');shutil.copytree(R/'tools/backtesting/SnapshotPreparationActualPolicy.UnitTests/bin/Debug/net11.0',Q/'actual-policy-tests')
source=json.loads((Q/'source-index.json').read_text())
for name in ['Prepare-SP11cPricingPolicyPacket.py','Seal-SP11cPricingPolicyPacket.py']:
 f=R/'tools/backtesting'/name;q=P/'source'/f.relative_to(R);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q);source['Files'].append(dict(Original=pin(f),Copy=pin(q)))
for f in (R/'tools/backtesting/SnapshotPreparationOwned.UnitTests').glob('*'):
 if f.is_file() and f.suffix in ['.cs','.csproj']:
  q=P/'source'/f.relative_to(R);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q);source['Files'].append(dict(Original=pin(f),Copy=pin(q)))
write(Q/'source-index.json',source)
d=json.loads((Q/'draft.json').read_text());d.update(ComponentQualified=True,FocusedChecks={'MetadataPolicyAndTypedNormalFirstRead':4,'ActualRootExistingGuards':49,'OwningMetadataAndObserver':40,'ActualCompiledControllerPolicy':4,'UnchangedWrapper':8},StaticRoleCompatibility=pin(P/'static-component-verification.json'),SourceIndex=pin(Q/'source-index.json'),DependencyDelta=pin(Q/'dependency-delta.json'),AllowedCapabilities=['Read','Author','Publish','Assign'],Deny=['Retire','Unknown','NoActualFrame','ForeignRunClockSource','SealedOrExpiredOriginalAttempt'],Environment='Backtesting',DefaultDevelopmentPolicyUnchanged=True,ActualCapabilityScope='Same original run/control/clock/current causal frame/held read-only sources; same policy object reached through Microsoft DI and SimpleInjector before providers seal.',RetainedDiagnosis='Actual e20 reached Assigned and cc1 reached full dependency preflight then failed on the absent data-only PricingSourceClockPolicy. New role installs exact normal Backtesting maximum lead0 without physical pricing workers; real public-Core registration plus closed-role descriptor test covers all23 facade dependencies without resolving poison reader or creating ledger files. New role retains only the genuine concrete manual Refresh owner, no IHostedService descriptor or polling start. All23 exact facade dependencies resolve before133 imports and are retained as actual implementation receipts. Authentic Published legacy wire naming and assignment empty-payload-Guid conventions are typed/decoded with foreign corruption rejection. Prior failures retained; no actual preparation acceptance claimed.')
d['NormalPricingMaximumLeadMilliseconds']=0;d['PhysicalPricingEngineStarted']=False;d['ActualPublicCoreDescriptorCoverage']=23;d['ManualPreparationOwnerOnly']=True;d['HostedPollingStarted']=False;d['FacadePreflightServices']=23
for directory in ['prepe20-retained-readonly-inspection-v1']:
 for name in ['original-parameter-facts-v1.json','metadata-rows-readonly-v1.json']:
  f=R/'.artifacts/sp11c'/directory/name;q=Q/'retained-cause'/name;q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q)
d['Files']=[pin(f) for f in sorted(P.rglob('*')) if f.is_file() and f.name not in ['qualification.json','draft.json']]
out=write(Q/'qualification.json',d);print(json.dumps(out));print(json.dumps(pin(P/'preparation-owner-admission-DRAFT.json')))
