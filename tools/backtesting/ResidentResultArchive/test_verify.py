import copy,json,tempfile,pathlib,unittest,zipfile
import verify as v

def fixture():
    rid='11111111-2222-3333-4444-555555555555';epoch='aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee'
    run=dict(runId=rid,generation=7,revision=29,isTerminal=True)
    f=dict(runId=rid,sourceEpoch=epoch,flat=True,drained=True,joined=True,releaseQualified=True)
    a=dict(phase='Complete',dropped=0,unconfirmed=0,finalizedSnapshots=4,committedEvents=28)
    output=dict(run=run,financialStatus=f,auditStatus=a,saveState='SaveFailed',financialView=dict(runId=rid,sourceEpoch=epoch,accountAlias='paper',cashBalance=100,complete=True,retired=True))
    audit=dict(database='ifm_ram_'+rid.replace('-',''),signals=[],decisions=[],groups=[],projectionEvents=[],projectionSources=[],committedEvents=[])
    def binary(b):return '\\x'+b.hex()
    def event(payload):
        rev=len(audit['projectionEvents'])+1; eid=str(rev);payload.update(eventId=eid,schema=dict(name='test'))
        raw=json.dumps(payload).encode();audit['projectionEvents'].append(dict(stream='stream',revision=rev,event_identity=eid,payload_utf8=binary(raw),payload_hash=v.digest(raw),schema_name='test',projection_state='Projected'))
        audit['committedEvents'].append(dict(stream='stream',streamversion=rev,eventpayload='00'))
        return eid
    group=dict(groupId='group');group_event=None
    for i in range(4):
        identity=dict(evaluationId=str(i),evaluationScopeId=rid)
        can=('snapshot'+str(i)).encode();h=v.digest(can);snap=dict(identity=identity,snapshotHash=h)
        sid=event(dict(snapshot=copy.deepcopy(snap)))
        audit['signals'].append(dict(evaluation_id=str(i),group_id='group',scope_id=rid,source_epoch=epoch,recording_state='Complete',snapshot_canonical=binary(can),snapshot_hash=h,snapshot_data=snap,strategy_code=str(i),origin_event=sid,finalized_data=dict(identity=identity)))
        for ordinal in range(1,6):
            result=dict(identity=identity,decisionId=f'{i}-{ordinal}',groupEvidence=group)
            did=event(dict(result=copy.deepcopy(result)));can=f'decision{i}-{ordinal}'.encode()
            audit['decisions'].append(dict(evaluation_id=str(i),snapshot_hash=h,result_canonical=binary(can),content_hash=v.digest(can),operator_ordinal=ordinal,result_data=result,decision_id=result['decisionId'],origin_event=did))
            group_event=did
        finalized=dict(identity=identity);event(finalized)
        audit['signals'][-1]['finalized_data']=copy.deepcopy(finalized)
    can=b'group';audit['groups']=[dict(group_id='group',group_canonical=binary(can),content_hash=v.digest(can),origin_event=group_event,group_evidence=group)]
    audit['projectionSources']=[dict(stream='stream',revision=28)]
    return {'status-before.json':dict(currentRun=run),'status-after.json':dict(currentRun=copy.deepcopy(run)),'output.json':output,'source-owned-audit.json':audit,
    'source-join.json':dict(RunId=rid,SourceEpoch=epoch,FinancialRetired=True,QuotesSynthesized=False,StrategyReplay=False,AdmittedRows=1,MonitoringObservations=1),
    'resident-runtime-identity.json':dict(Boundary='RunJoined/'+rid.replace('-',''),Operations=dict(ActorReset=0)),
    'emulator-ledger.json':dict(IsolationScope='backtesting/'+rid.replace('-','')+'/7',AccountAlias='paper',Cash=100,Positions=[],Orders=[]),
    'charts.json':dict(metrics=dict(consumedSourceRows=1,publishedPoints=1))}

class ArchiveTests(unittest.TestCase):
    def check(self,data):return v.validate(lambda p:json.dumps(data[p]).encode())
    def test_valid_and_zip_round_trip(self):
        f=fixture();self.assertEqual(self.check(f)['decisions'],20)
        with tempfile.TemporaryDirectory() as d:
            for name,data in f.items():pathlib.Path(d,name).write_text(json.dumps(data))
            v.create(d);self.assertTrue(v.verify(pathlib.Path(d,'archive.zip'))['verified'])
    def test_rejects_material_omissions_and_tampering(self):
        mutations=[lambda f:f['source-owned-audit.json']['decisions'].pop(),lambda f:f['source-owned-audit.json']['projectionSources'].clear(),lambda f:f['source-owned-audit.json']['signals'][0].update(scope_id='wrong'),lambda f:f['source-owned-audit.json']['signals'][0].update(source_epoch='wrong'),lambda f:f['source-owned-audit.json']['signals'][0].update(snapshot_canonical='\\x00'),lambda f:f['emulator-ledger.json'].update(IsolationScope='wrong'),lambda f:f['status-after.json']['currentRun'].update(revision=30),lambda f:f['source-owned-audit.json']['projectionEvents'][0].update(payload_utf8='\\x00'),lambda f:f['source-owned-audit.json']['committedEvents'].pop(),lambda f:f['source-owned-audit.json']['signals'][0]['snapshot_data'].update(extra='invented'),lambda f:f['source-join.json'].update(AdmittedRows=2)]
        for mutation in mutations:
            with self.subTest(mutation=mutation):
                f=fixture();mutation(f)
                with self.assertRaises((ValueError,KeyError)):self.check(f)
    def test_rejects_zip_byte_tampering(self):
        with tempfile.TemporaryDirectory() as d:
            for name,data in fixture().items():pathlib.Path(d,name).write_text(json.dumps(data))
            v.create(d);old=pathlib.Path(d,'archive.zip');bad=pathlib.Path(d,'bad.zip')
            with zipfile.ZipFile(old) as src,zipfile.ZipFile(bad,'w') as dest:
                for name in src.namelist():dest.writestr(name,b'{}' if name=='charts.json' else src.read(name))
            with self.assertRaisesRegex(ValueError,'hash/length'):v.verify(bad)
if __name__=='__main__':unittest.main()
