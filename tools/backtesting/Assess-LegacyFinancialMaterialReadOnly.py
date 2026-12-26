"""Read-only subject-bound legacy financial/material evidence inspection. Grants no trust or financial actions."""
import argparse,collections,datetime,hashlib,json,pathlib,uuid,os,decimal,zipfile,io
BASE=pathlib.Path('E:/IFM/Backtesting')
def digest(b):return hashlib.sha256(b).hexdigest()
def strict(raw):
 def pairs(v):
  d={}
  for k,x in v:
   if k in d:raise ValueError('DuplicateJsonProperty:'+k)
   d[k]=x
  return d
 return json.loads(raw,object_pairs_hook=pairs)
def read(path,pins,bound=16777216):
 p=pathlib.Path(path);full=p.resolve();root=BASE.resolve()
 if not full.is_relative_to(root):raise ValueError('PathOutsideOriginalStateRoot')
 for part in [p,*p.parents]:
  if part.exists() and part.lstat().st_file_attributes&0x400:raise ValueError('ReparsePointForbidden')
 if not p.is_file():raise FileNotFoundError(str(p))
 if p.stat().st_size>bound:raise ValueError('OriginalByteBound')
 raw=p.read_bytes();pins.append(dict(path=str(p),bytes=len(raw),sha256=digest(raw)));return raw

def assess(row):
 rid=row['runId'];worker=BASE/'control/workers'/rid.replace('-','');pins=[];issues=[];facts={};missing=[]
 out=dict(operationId=row['operationId'],runId=rid,generation=row['generation'],requestSha256=row['requestSha256'],targetRegistrySha256=row['targetRegistrySha256'],originalPayloadSha256=row['originalPayloadSha256'],originalStage=row['stage'],scope='AcceptedOriginalControlRun',financialClosureQualified=False,trustGranted=False)
 def load(path):
  try:return strict(read(path,pins))
  except FileNotFoundError:missing.append(str(path));return None
  except (ValueError,OSError) as e:issues.append(str(e));return None
 invocation=load(worker/'invocation.json')
 if invocation:
  run=invocation.get('Run',{});actual=[run.get('Id',{}).get('Value'),run.get('Generation'),run.get('OperationId'),run.get('RequestSha256'),run.get('TargetRegistrySha256')];expected=[rid,row['generation'],row['operationId'],row['requestSha256'],row['targetRegistrySha256']]
  if actual!=expected:issues.append('InvocationSubjectMismatch')
  else:
   facts['invocationSubjectBound']=True;facts['mutableDirectoryRetained']=pathlib.Path(invocation['MutableDirectory']).exists();out['mutableDirectory']=invocation['MutableDirectory'];inp=invocation['Input'];out['sourceManifestSha256']=inp['SourceManifestSha256'];out['strategyPresetSha256']=inp['StrategyPresetSha256']
   for key,sha in [('SourceManifestPath',inp['SourceManifestSha256']),('StrategyPresetPath',inp['StrategyPresetSha256']),('TargetManifestPath',row['targetRegistrySha256'])]:
    try:
     if digest(read(invocation[key],pins))!=sha:issues.append(key+'HashMismatch')
    except (OSError,ValueError) as e:missing.append(str(invocation[key]))
 completion=load(worker/'completed.json');report=None
 if completion:
  if [completion.get('RunId'),completion.get('Generation'),completion.get('RequestSha256'),completion.get('TargetRegistrySha256')]!=[rid,row['generation'],row['requestSha256'],row['targetRegistrySha256']]:issues.append('CompletionSubjectMismatch')
  else:
   facts['completionSubjectBound']=True;facts['reportedOutcome']=completion.get('Outcome');facts['reportedAdmissionStopped']=completion.get('AdmissionStopped');facts['reportedCausalWorkDrained']=completion.get('CausalWorkDrained');facts['reportedFinancialReconciled']=completion.get('FinancialReconciled')
   path=worker/'completion-evidence.json'
   try:
    raw=read(path,pins)
    if digest(raw)!=completion['EvidenceSha256']:issues.append('ArchivedOwningEvidenceHashMismatch')
    else:report=strict(raw);facts['archivedOwningEvidenceHashVerified']=True;facts['completionReceiptMatchesAuthoritativeSqlEvidenceHash']=pins[-2]['sha256']==row['evidenceSha256'] if len(pins)>1 else False
   except (OSError,ValueError) as e:missing.append(str(path))
 if report:
  f=report.get('Financial',{});s=report.get('Subscriptions',{});p=report.get('RequiredProjections',{});capital=f.get('CapitalAudit',{})
  facts['financial']=f;facts['subscriptions']=s;facts['requiredProjections']=p
  if s.get('SingleActorExecution',{}).get('Native'):
   n=s['SingleActorExecution']['Native']
   if n.get('RunId')!=rid or n.get('Generation')!=row['generation']:issues.append('NativeFinancialProofSubjectMismatch')
  zeroFinancial=['OpenPositions','HeldCapacityRows','WorkingCapacityRows','PositionCapacityRows','CashFundingReservedUsd','FundingAboveMarginUsd','FinancialMarginReservedUsd','MarginHeldUsd','UnrealizedPnlUsd']
  zeroSubs=['UnknownAuthorities','ActiveBusinessLeases','PendingHandoffs','PendingProjectionEvents','PendingOutbox','RejectedProjectionEvents']
  zeroProj=['MissingDispositions','UnresolvedDispositions','FailedDispositions','IdentityMismatches','RoutingMismatches','UnpublishedOutbox','UnavailableProjectors','UndecodableSources']
  financialOk=f.get('Reconciled') is True and f.get('Differences')==[] and capital.get('Verified') is True and capital.get('Differences')==[] and all(f.get(k)==0 for k in zeroFinancial)
  subsOk=s.get('Reconciled') is True and s.get('Differences')==[] and all(s.get(k)==0 for k in zeroSubs)
  projOk=p.get('Reconciled') is True and p.get('Differences')==[] and all(p.get(k)==0 for k in zeroProj)
  facts['archivedZeroFinancialObligationsReportVerified']=financialOk;facts['archivedZeroSubscriptionObligationsReportVerified']=subsOk;facts['archivedZeroRequiredProjectionObligationsReportVerified']=projOk
  facts['positiveOrUnknownFinancialObligations']={k:f.get(k,'Missing') for k in zeroFinancial if f.get(k)!=0}
  D=lambda v:decimal.Decimal(str(v));arithmetic=[]
  for name,actual,expected in [('NetEqualsGrossMinusCommission',f.get('NetPnlUsd'),D(f.get('GrossPnlUsd',0))-D(f.get('CommissionsUsd',0))),('FinancialEqualsEmulatorCash',f.get('LedgerCashUsd'),f.get('EmulatorCashUsd')),('CapitalPlusNetEqualsCash',f.get('LedgerCashUsd'),D(capital.get('CapitalCashUsd',0))+D(f.get('NetPnlUsd',0)))]:
   arithmetic.append(dict(rule=name,verified=actual is not None and D(actual)==D(expected)))
  fills=[fill for trade in f.get('StrategyTrades',[]) for side in ('OpeningFills','ClosingFills') for fill in trade.get(side,[])]
  if fills:
   arithmetic.append(dict(rule='EmbeddedOriginalFillCommissionsEqualReport',verified=sum((D(x['Commission']) for x in fills),D(0))==D(f.get('CommissionsUsd',0))))
   arithmetic.append(dict(rule='EmbeddedFillCountEqualsBrokerFills',verified=len(fills)==f.get('BrokerFills')))
   arithmetic.append(dict(rule='EmbeddedFillNetQuantityZeroByContract',verified=all(sum(D(x['SignedQuantity']) for x in fills if x.get('ContractId')==contract)==0 for contract in {x.get('ContractId') for x in fills})))
  facts['independentEmbeddedArithmetic']=arithmetic
  facts['financialOriginalRolesNotEmbedded']=['AccountBalanceRows','TrialBalanceRows','CapacityScopeRows','CapitalJournalProjectionFacts','PendingBrokerOperationSourceRows']
  facts['embeddedActualFillRecords']=len(fills)

  if invocation:
   ledger=pathlib.Path(invocation['MutableDirectory'])/'emulator-ledger.json'
   try:
    raw=read(ledger,pins);facts['originalLedgerHashVerified']=digest(raw).lower()==f.get('EmulatorLedgerSha256','').lower()
    facts['originalLedgerHashVerified']=False;facts['originalLedgerCanonicalHashVerification']='PendingFrozenNormalCheckpointCodec_RawFileShaNotSemanticLedgerHash';facts['originalLedgerRetained']=True
   except (OSError,ValueError):missing.append(str(ledger));facts['originalLedgerHashVerified']=False
  for key in ('ChartArchive','ResultsArchive'):
   art=completion.get(key)
   if art:
    try:
     archived=worker/'charts.zip' if key=='ChartArchive' and (worker/'charts.zip').is_file() else pathlib.Path(art['Path'])
     raw=read(archived,pins,268435456);facts[key+'OriginalVerified']=digest(raw)==art['Sha256'] and len(raw)==art['Bytes']
     if not facts[key+'OriginalVerified']:issues.append(key+'Mismatch')
     if key=='ChartArchive' and facts[key+'OriginalVerified']:
      with zipfile.ZipFile(io.BytesIO(raw)) as z:
       manifest=strict(z.read('manifest.json'))
       facts['archivedChartManifestSubjectBound']=manifest.get('runId')==rid and manifest.get('generation')==row['generation'];facts['archivedChartContentRoles']=sorted(set(n.split('/')[-1] for n in z.namelist()))
       if not facts['archivedChartManifestSubjectBound']:issues.append('ChartManifestSubjectMismatch')
    except (OSError,ValueError):missing.append(art['Path']);facts[key+'OriginalVerified']=False
 out['assessment']='ArchivedReconciliationCheckpoint_OriginalFinancialRecordsIncomplete' if facts.get('archivedZeroFinancialObligationsReportVerified') and facts.get('archivedZeroSubscriptionObligationsReportVerified') and facts.get('archivedZeroRequiredProjectionObligationsReportVerified') and not issues else 'Unresolved_OriginalEvidenceMissingOrNonzeroOrInvalid'
 out['facts']=facts;out['issues']=issues;out['missingOriginals']=sorted(set(missing));out['originalEvidencePins']=pins
 out['requirementsBeforeTrust']=['Independent worker/join/ownership subject verification','Original financial journal/ledger/projection material-preservation qualification or separately justified immutable owning-checkpoint acceptance','Explicit separately approved exact-subject disposition; no grant from terminal stage']
 return out

def main():
 ap=argparse.ArgumentParser();ap.add_argument('qualified_sql');ap.add_argument('output');a=ap.parse_args();src=pathlib.Path(a.qualified_sql).read_bytes();db=strict(src);rows=[assess(r) for r in db['operations']];c=collections.Counter(x['assessment'] for x in rows)
 out=dict(schema='IFM.Backtesting.LegacyFinancialMaterialAssessment.v1',capturedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),mode='ReadOnlyOriginalFiles_NoServiceOrDatabaseOrFinancialWrites',qualifiedSqlSha256=digest(src),subjectCount=len(rows),assessmentCounts=dict(c),financialClosureQualifiedCount=0,trustGrantedCount=0,rows=rows)
 path=pathlib.Path(a.output)
 with path.open('x',encoding='utf-8') as f:json.dump(out,f,indent=2);f.write('\n')
 print(json.dumps(dict(subjects=len(rows),counts=c,output=str(path),sha256=digest(path.read_bytes()))))
if __name__=='__main__':main()
