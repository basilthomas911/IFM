"""Offline exact source extraction: no database, evaluator or trading invocation."""
import base64, hashlib, json, pathlib, shutil
repo=pathlib.Path(__file__).resolve().parents[3]
root=sorted((repo/'.artifacts/sp11b/normal-audit-package-v1').iterdir())[-1]
original=repo/'.artifacts/w04/private/components/sp10-batch-6f89bf72842c42738258c477ffbd508b/runtime/preserved/b0f1a84c135b4487a9b7ff323b2e6514'
acceptance=repo/'.artifacts/sp10/offline-v11-oracle-revision-verification-v3/MorningBull.FreshRepeat/verification-result.json'
case=repo/'.artifacts/sp10/provenance-rebound-v11/20261219T225815870546Z/opening/case.json'
def pin(p):
 p=p.resolve();b=p.read_bytes();return dict(Path=str(p),Bytes=len(b),Sha256=hashlib.sha256(b).hexdigest())
def save(p,x):
 if p.exists():raise ValueError('New file required: '+str(p))
 p.write_text(json.dumps(x,indent=2)+'\n',encoding='utf-8');return pin(p)
def copy(p,d):
 if d.exists():raise ValueError('New copy required')
 shutil.copyfile(p,d);assert pin(p)['Sha256']==pin(d)['Sha256'];return pin(d)
assert pin(acceptance)['Sha256']=='96d834dddc3db320f1436a646fbb3adf16338aa456d3dcc3e8459362a6fa9646'
a=json.loads(acceptance.read_text());assert a['Report']['OpeningDecisionAccepted'] is True and not a['Report']['Failures']
assert a['Inputs']['Case']['Sha256']==pin(case)['Sha256']
observation=original/'actual-database-observation.json';obs=json.loads(observation.read_text())
assert a['Inputs']['FinalObservation']['Sha256']==pin(observation)['Sha256']
assert obs['auditSourceComplete'] and obs['readModelsComplete'] and obs['noFinancialMutation']
sql=root/'original-event-log-exact.sql';rows=[];reading=False
for line in sql.read_text().splitlines():
 if line.startswith('COPY public.event_log '):reading=True;continue
 if not reading:continue
 if line=='\\.':reading=False;break
 columns=line.split('\t');assert len(columns)==8
 encoded=columns[4];assert encoded.startswith('\\\\x')
 data=bytes.fromhex(encoded[3:]);rows.append((int(columns[2]),int(columns[3]),hashlib.sha256(data).hexdigest(),data))
by_sha={r[2]:r for r in rows};assert len(by_sha)==len(rows)==len(obs['sourceEvents'])==28
sources=[]
for source in obs['sourceEvents']:
 version,revision,sha,data=by_sha[source['encodedEventSha256']]
 assert version==source['eventVersion'] and revision==source['revision']
 kind=source['type'].split(',')[0].split('.')[-1]
 sources.append(dict(Kind=kind,OriginalEventVersion=version,OriginalStreamRevision=revision,EncodedSha256=sha,EncodedBase64=base64.b64encode(data).decode('ascii')))
inputs=root/'inputs';inputs.mkdir()
receipt=save(inputs/'offline-extraction.json',dict(Schema='IFM.SP11b.OriginalCommittedSourceExtraction.v1',Tool=pin(repo/'.artifacts/blocker-resolution/tools/postgresql-18.7-1/server/pgsql/bin/pg_restore.exe'),OriginalDump=pin(repo/'.artifacts/w04/private/components/sp10-batch-6f89bf72842c42738258c477ffbd508b/claims/owned-backends/1d2613506a262fe7fea49944630ebee4/complete-postgres-original.dump'),ExactSql=pin(sql),OriginalObserver=pin(observation),IndependentOpeningAcceptance=pin(acceptance),RawEnvelopes=28,AllOriginalEncodedHashesMatched=True,DatabaseOpened=False,StrategyEvaluations=0,CommandArguments=['--data-only','--schema=public','--table=event_log','--file',str(sql),'OriginalDump.Path'],ExtractionScope='Offline file decoding only; original MessagePack bytes unchanged. Failed command/empty first selection retained separately.'))
artifact=save(inputs/'committed-sources.json',dict(Version=1,Contract='NormalAuditCommittedSources.v1',OriginalAcceptedEvidence=copy(observation,inputs/'accepted-observation.json'),ExpectedCase=copy(case,inputs/'case.json'),Sources=sources,IndependentOpeningAcceptance=copy(acceptance,inputs/'independent-opening-acceptance.json'),OfflineExtractionReceipt=receipt))
print(json.dumps(dict(Root=str(root),SourceArtifact=artifact,ExtractionReceipt=receipt),indent=2))
