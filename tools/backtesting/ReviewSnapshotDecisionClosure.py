"""Readonly aggregate consistency review; does not rerun a verifier, application or database."""
from pathlib import Path
import hashlib,json,os
ROOT=Path(__file__).resolve().parents[2]
AGGREGATE=ROOT/'.artifacts/sp10/v13-decision-sequence-qualification-v1.json'
checked={}
def native(p):return '\\\\?\\'+os.path.abspath(p)
def data(p):return Path(native(p)).read_bytes()
def read(p):return json.loads(data(p))
def need(v,message):
 if not v:raise ValueError(message)
def pin(p):
 b=data(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def verify(p):
 path=p['Path']
 if path not in checked:checked[path]=pin(path)
 need(checked[path]['Bytes']==p['Bytes']and checked[path]['Sha256']==p['Sha256'],'pin mismatch '+path)
def pins(v):
 if isinstance(v,dict):
  if {'Path','Bytes','Sha256'}<=v.keys():verify(v)
  for x in v.values():pins(x)
 elif isinstance(v,list):
  for x in v:pins(x)
j=read(AGGREGATE);need(pin(AGGREGATE)['Sha256']=='8876668cdaa2a7be0f3bdb6ae25ddd921fc906c73bfb03d64b3565552619a5d4','aggregate pin')
pins(j);rows=j['Selected'];need(len(rows)==16,'selected count');need(len({r['CaseId']for r in rows})==16,'unique selected cases')
roster=read(j['CompleteDeclaredRoster']['Path']);need({x['CaseId']for x in roster['Cases']}=={r['CaseId']for r in rows},'exact declared roster')
need([sum(r[k]for r in rows)for k in ['Groups','Snapshots','OperatorDecisions']]==[26,104,520],'counts')
code=None;profiles=set();databases=set();principals=set();runs=set();verifications=[]
for r in rows:
 c=read(r['Case']['Path']);need(len(c['snapshots'])==r['Snapshots'],'snapshot count')
 need(len({s['identity']['groupId']for s in c['snapshots']})==r['Groups'],'unique groups')
 need(r['OperatorDecisions']==r['Snapshots']*5,'five stages per evaluation')
 v=read(r['Verification']['Path']);pins(v['Inputs']);report=v['Report']
 need(report.get('DecisionMatrixAccepted',report.get('OpeningDecisionAccepted'))is True and report['Failures']==[],'independent acceptance')
 need(report.get('OperatorRecords',report.get('ActualOperatorRecords'))==r['OperatorDecisions'],'observed operators')
 need(report['FinancialLifecycle']=='NotExecuted_NotQualified'and v['FinancialLifecycleExecuted']is False,'financial scope')
 a=read(r['Admission']['Path']);pins(a);need(a['BootstrapQualified']is True and a['FinancialExecutionPermitted']is False,'bootstrap permission')
 need(a['WorkerManifest']==r['WorkerManifest']and a['Profile']==r['Profile'],'admission role identity')
 w=read(r['WorkerManifest']['Path']);pins(w);p=read(r['Profile']['Path']);profiles.add(w['ProfileId'])
 need(p['profile']in ['SnapshotDecision','StatefulSnapshotSequence']and p['profileId']==w['ProfileId']and w['ProfileId']==p['profile']+'.Runtime.v1','nonfinancial roles')
 ownercode={Path(f['Path']).name:f['Sha256']for f in w['Files']if f['Path'].endswith(('.dll','.exe','.deps.json','.runtimeconfig.json'))}
 if code is None:code=ownercode
 else:need(code==ownercode,'same frozen code across profiles')
 exit=read(v['Inputs']['WorkerExit']['Path']);process=read(v['Inputs']['ProcessExit']['Path']);effect=read(v['Inputs']['EffectAudit']['Path'])
 for x in [exit,process]:need(x['RunId']==r['RunId']and x['ProfileSha256']==r['Profile']['Sha256']and x['PackageSha256']==r['WorkerManifest']['Sha256'],'actual run/profile/package')
 need(process['ExitCode']==0 and process['EvidenceKind']=='AuthenticatedRetainedOsProcessHandle','actual process exit')
 need(exit['Status']=='Joined'and exit['SnapshotWorkflowJoined']and exit['SnapshotWorkflowStarted']and not exit['FinancialPermission'],'actual workflow join')
 need(exit['Cut']['NativeAcknowledgedSequence']==0,'supplied snapshot scope')
 need(not effect['ExecutableFinancialCredentialsBound']and not effect['FinancialAdapterBound']and effect['FinancialEffectAttempts']==effect['FinancialMutationsObserved']==0 and effect['FinancialStateBeforeSha256']==effect['FinancialStateAfterSha256'],'financial canary')
 need(r['RunId']not in runs and r['Database']not in databases and r['Principal']not in principals,'fresh isolated run resources');runs.add(r['RunId']);databases.add(r['Database']);principals.add(r['Principal'])
 verifications.append(r['Verification'])
repeat=read(j['FreshOpeningRepeat']['Path']);pins(repeat);need(repeat['Accepted']and not repeat['FinancialLifecycleQualified'],'repeat scope')
x,y=repeat['Cases'];need(all(x[k]==y[k]for k in ['CaseSha256','Profile','Package']),'exact repeat identity');need(all(x[k]!=y[k]for k in ['RunId','Database','Principal']),'distinct repeat resources')
for item in [x,y]:
 b=read(item['Baseline']['Path']);need(b['totalRows']==0 and b['observedAllTables']and b['noFinancialMutation']and not b['hasUnclassifiedRows']and not b['hasFinancialEffects'],'actual empty repeat baseline')
main=read(j['PostRunVerifications'][0]['Path']);need([main[k]for k in ['Accepted','Failed','NotExecuted']]==[14,1,1],'retained original main result')
failed=next(r for r in main['Results']if r['Status']=='Failed');verify(failed['Invocation']);failure=read(failed['Invocation']['Path']);need(failure['ExitCode']!=0 and not failure['DecisionAcceptanceQualified'],'failed attempt retained')
stderr=data(failure['Stderr']).decode('utf-8-sig');need('SNAPSHOT.PROFILE.OWNER_OR_IDENTITY'in stderr,'specific original profile failure')
need(next(r for r in rows if r['CaseId']==failed['CaseId'])['Invocation']['Sha256']!=failed['Invocation']['Sha256'],'fresh correction not failed-attempt substitution')
need(j['DevelopmentStarted']is False and j['FinancialLifecycleRun']is False,'aggregate scope')
output={'Schema':'IFM.SP10.IndependentClosureConsistencyReview.v1','Accepted':True,'Aggregate':pin(AGGREGATE),'Cases':16,'Groups':26,'Snapshots':104,'OperatorRecords':520,'UniqueAcceptedRuns':len(runs),'SameCodeAcrossRoleManifests':True,'RoleProfiles':sorted(profiles),'FreshRepeatSeparatelyQualified':True,'FreshRepeatNotAddedToMatrixCounts':True,'OriginalFailedAttemptRetained':failed['Invocation'],'FailedAttemptStaysRejected':True,'CheckedPins':len(checked),'Scope':'Aggregate/source-pin/profile/actual-exit/no-financial consistency review only. Existing independent postrun acceptance retained; no new strategy execution, SQL/NATS/native or financial lifecycle acceptance.','VerifierInvoked':False,'ApplicationInvoked':False,'DatabaseOpened':False,'ReviewerSource':pin(__file__)}
out=ROOT/'.artifacts/sp10/independent-v13-closure-review-v1.json';out.write_text(json.dumps(output,indent=2),encoding='utf-8');print(json.dumps(pin(out)))
