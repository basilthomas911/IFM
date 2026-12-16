import copy,hashlib,importlib.util,json,lzma,tempfile,unittest
from pathlib import Path
from unittest.mock import patch

spec=importlib.util.spec_from_file_location('reuse',Path(__file__).resolve().parents[1]/'Verify-MorningBullHistoryReuse.py')
M=importlib.util.module_from_spec(spec);spec.loader.exec_module(M)

class Tests(unittest.TestCase):
    def exercise(self,fault=None):
        with tempfile.TemporaryDirectory() as directory:
            reports=[];archives=[]
            for i in range(2):
                root=Path(directory)/str(i);(root/'mutable').mkdir(parents=True);run='run'+str(i)
                report={'accepted':{'runid':run},'input':{'operationid':run+'-start','frozen':'same'}}
                history={'runid':run,'historyscope':run,'prepared':{'key':'key','fixturesha256':'fixture','featuressha256':'features',
                    'expectedsessions':2,'cachehits':2,'historicalcalculations':0,'originalfilesverified':True,
                    'historicalimportmilliseconds':10,'coldpreparationmilliseconds':300000},
                    'freshcompletioneventids':[run+'-1',run+'-2'],'freshcalibrationids':[run+'-guard'],
                    'guards':[{'threshold':10}],'guardvaluessha256':'guard','importedfeaturessha256':'features'}
                fresh={'runid':run,'initialcashusd':50000,'orders':0,'positions':0,'priorsubmissionidentities':0,
                    'priorfinancialbook':False,'freshfinancialauthority':True}
                execution={'grant':{'grantid':run,'ownergeneration':run},'broker':{'orders':[{'request':{'operationid':run+'-order'}}]}}
                bounds={'Kind':'Bounds','SourceCount':5,'Database':'database'+str(i),'Role':'principal'+str(i)}
                if i==1 and fault:
                    if fault=='database':bounds['Database']='database0'
                    if fault=='grant':execution['grant']['grantid']='run0'
                    if fault=='history-events':history['freshcompletioneventids'][0]='run0-1'
                    if fault=='recalculation':history['prepared']['historicalcalculations']=1
                    if fault=='features':history['importedfeaturessha256']='different'
                    if fault=='cash':fresh['initialcashusd']=50398
                    if fault=='book':fresh['priorfinancialbook']=True
                    if fault=='controller-operation':report['input']['operationid']='run0-start'
                    if fault=='frozen-input':report['input']['frozen']='different'
                values={'standard-driver-report.json':report,'mutable/history-reuse.json':history,'mutable/fresh-trading-state.json':fresh,
                    'mutable/single-actor-original-evidence.json':execution,'mutable/emulator-ledger.json':{}}
                files=[]
                for name,value in values.items():
                    p=root/name;p.write_text(json.dumps(value));files.append({'copy':str(p),'sha256':hashlib.sha256(p.read_bytes()).hexdigest()})
                pg=root/'owned-pg.xz'
                with lzma.open(pg,'wt') as stream:stream.write(json.dumps(bounds)+'\n')
                (root/'original-artifacts-proof.json').write_text(json.dumps({'allcopiesbyteidentical':True,'originaldriverresult':'Passed',
                    'runid':run,'sourcesinspected':5,'ownedpostgres':{'path':str(pg)},'files':files}))
                reports.append(root/'standard-driver-report.json');archives.append(root)
            # Actual profitable-lifecycle validation is separately tested and always called by the real verifier.
            def qualified(r,proof,ledger):return {'RunId':r['accepted']['runid'],**{k:'same' for k in ['ExitReason','OpeningPrice','ClosingPrice','GrossPnlUsd','CommissionsUsd','NetPnlUsd','FinalCashUsd']}}
            with patch.object(M.P,'qualify',side_effect=qualified):return M.verify(reports,archives)

    def test_two_independent_repeats_pass(self):self.assertTrue(self.exercise()['Passed'])
    def test_reused_state_changed_features_or_recalculation_fail(self):
        for fault in ['database','grant','history-events','recalculation','features','cash','book','controller-operation','frozen-input']:
            with self.subTest(fault=fault),self.assertRaises(ValueError):self.exercise(fault)

if __name__=='__main__':unittest.main()
