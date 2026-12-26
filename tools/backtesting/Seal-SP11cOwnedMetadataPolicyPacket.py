from pathlib import Path
import json,hashlib,shutil
R=Path(__file__).resolve().parents[2];P=R/'.artifacts/sp11c/prepared-normal-owned-v1/20261220T114430232638Z';Q=P/'qualification'
def pin(p):
 p=Path(p).resolve();return dict(Path=str(p),Bytes=p.stat().st_size,Sha256=hashlib.sha256(p.read_bytes()).hexdigest())
def write(p,d):p.write_text(json.dumps(d,indent=2));return pin(p)
for f in (R/'.artifacts/sp11c/preparation-metadata-policy-v1/test-results').glob('*.trx'):shutil.copy2(f,Q/'test-results'/f.name)
shutil.copytree(R/'tools/backtesting/SnapshotPreparationOwned.UnitTests/bin/Debug/net11.0',Q/'owned-tests')
source=json.loads((Q/'source-index.json').read_text())
for name in ['Prepare-SP11cOwnedMetadataPolicyPacket.py','Seal-SP11cOwnedMetadataPolicyPacket.py']:
 f=R/'tools/backtesting'/name;q=P/'source'/f.relative_to(R);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q);source['Files'].append(dict(Original=pin(f),Copy=pin(q)))
for f in (R/'tools/backtesting/SnapshotPreparationOwned.UnitTests').glob('*'):
 if f.is_file() and f.suffix in ['.cs','.csproj']:
  q=P/'source'/f.relative_to(R);q.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(f,q);source['Files'].append(dict(Original=pin(f),Copy=pin(q)))
write(Q/'source-index.json',source)
d=json.loads((Q/'draft.json').read_text());d.update(ComponentQualified=True,FocusedChecks={'MetadataPolicyAndTypedNormalFirstRead':4,'ActualRootExistingGuards':45,'UnchangedOriginalObserverPolicyWrapper':44},StaticRoleCompatibility=pin(P/'static-component-verification.json'),SourceIndex=pin(Q/'source-index.json'),DependencyDelta=pin(Q/'dependency-delta.json'),AllowedCapabilities=['Read','Author','Publish','Assign'],Deny=['Retire','Unknown','NoActualFrame','ForeignRunClockSource','SealedOrExpiredOriginalAttempt'],Environment='Backtesting',DefaultDevelopmentPolicyUnchanged=True,ActualCapabilityScope='Same original run/control/clock/current causal frame/held read-only sources; same policy object reached through Microsoft DI and SimpleInjector before providers seal.',RetainedDiagnosis='Actual catalog publication succeeded; default Development-only parameter Read denies normal Backtesting before parameter SQL. Original failure remains retained; no actual normal preparation acceptance claimed.')
d['Files']=[pin(f) for f in sorted(P.rglob('*')) if f.is_file() and f.name not in ['qualification.json','draft.json']]
out=write(Q/'qualification.json',d);print(json.dumps(out));print(json.dumps(pin(P/'preparation-owner-admission-DRAFT.json')))
