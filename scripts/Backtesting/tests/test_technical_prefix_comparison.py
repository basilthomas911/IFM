"""Pure report comparison tests; no lifecycle, database or package scans."""
import copy
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


def module(name, path):
    spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m


folder=Path(__file__).resolve().parent
comparison=module('technical_comparison_tests',folder.parent/'Compare-BacktestingTechnicalPrefixes.py')
fixtures=module('technical_comparison_fixtures',folder/'test_technical_performance_collector.py')


class ComparisonTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.proofs={};self.reports=[]
        for index,enginehash in enumerate(('1'*64,'2'*64)):
            f=fixtures.TechnicalCollectorTests();f.setUp()
            run=f'00000000-0000-0000-0000-{index+1:012d}'
            f.run=run;f.accepted['runid']=run;f.output['run']['runid']=run;f.output['completion']['runid']=run;f.zero['RunId']=run
            replay=comparison.collector.module('technical_zero_orders_compare','Read-BacktestingTechnicalZeroOrders.py').replay_operation_id(run,1,'b'*64)
            f.output['completion']['operationid']=replay
            engine={'Path':f'/frozen/{enginehash}/engine.exe','Bytes':10,'Sha256':enginehash}
            dataset={'Version':1,'ReplayExecutable':engine,'MarketArchives':[{'Path':'/original/archive','Bytes':10,'Sha256':'9'*64,'SourceId':'es-1','NativeSource':1,'CoverageStartUtc':'2026-11-03T00:00:00Z','CoverageExclusiveEndUtc':'2026-11-04T00:00:00Z'}],
                     'InitialHistoryStartUtc':'2026-11-03T23:00:00Z','InitializationPublicationStartUtc':'2026-11-03T23:05:01Z',
                     'BusinessStartUtc':'2026-11-03T23:05:02.5246056Z','BusinessExclusiveEndUtc':f.proof['BusinessExclusiveEndUtc'],
                     'Seed':{'Sha256':'8'*64}}
            original=Path(self.temp.name)/f'original{index}.json';original.write_text(json.dumps(dataset))
            f.proof['OriginalDataset']={'Path':str(original)}
            f.packages=[{'Role':role,'Path':'/same/'+role.replace('/','_'),'Bytes':10,'Sha256':'e'*64}
                for role in ['WorkerExecutable','UiExecutable','Worker/current.dll','Host/current.dll']]
            f.packages.append({'Role':'NativeReplayExecutable',**engine})
            report=f.validate();report.update(ProvenancePath=str(index),RuntimePackagesBefore=f.packages,
                OriginalControllerOutput=f.output,OriginalControllerTerminalStatus={'worker':None,'activeRun':None,'currentRun':{'runId':run}},IdempotentStartRetry=True)
            self.proofs[str(index)]=(f.proof,dataset,f.settings);self.reports.append(report)
    def compare(self,**kwargs):
        return comparison.compare(*self.reports,'1'*64,'2'*64,provenance_reader=lambda p:self.proofs[p],**kwargs)
    def test_engine_only_pair_is_comparable_without_trading_claim(self):
        result=self.compare();self.assertEqual('Comparable',result['Result']);self.assertFalse(result['StrategyAcceptanceQualified'])
        self.assertEqual('NoCoverage',result['NativeBusinessParity']['Status'])
    def test_changed_managed_or_ui_package_rejected(self):
        for role in ['WorkerExecutable','UiExecutable','Worker/current.dll','Host/current.dll']:
            with self.subTest(role=role):
                original=copy.deepcopy(self.reports)
                for group in ['RuntimePackages','RuntimePackagesBefore']:
                    next(x for x in self.reports[1][group]if x['Role']==role)['Sha256']='f'*64
                with self.assertRaises(ValueError):self.compare()
                self.reports=original
    def test_changed_seed_data_or_range_rejected(self):
        for key in ['Seed','BusinessExclusiveEndUtc','MarketArchives']:
            old=copy.deepcopy(self.proofs['1'][1][key]);self.proofs['1'][1][key]='foreign'
            with self.subTest(key=key),self.assertRaises(ValueError):self.compare()
            self.proofs['1'][1][key]=old
    def test_nonzero_financial_subscription_and_independent_audit_rejected(self):
        for action in ['financial','subscriptions','audit']:
            saved=copy.deepcopy(self.reports)
            if action=='financial':self.reports[1]['OriginalControllerOutput']['results']['financial']['brokerFills']=1
            elif action=='subscriptions':self.reports[1]['OriginalControllerOutput']['results']['subscriptions']['rejectedprojectionevents']=1
            else:self.reports[1]['ZeroOrderAudit']['Counts']['TradeOrders']=1
            with self.subTest(action=action),self.assertRaises(ValueError):self.compare()
            self.reports=saved
    def test_changed_input_or_timer_count_rejected(self):
        for key in ['inputFrames','timerFrames']:
            old=self.reports[1]['OriginalControllerOutput']['results']['replay'][key]
            self.reports[1]['OriginalControllerOutput']['results']['replay'][key]=old+1
            with self.subTest(key=key),self.assertRaises(ValueError):self.compare()
            self.reports[1]['OriginalControllerOutput']['results']['replay'][key]=old
    def test_unexpected_engine_or_same_run_rejected(self):
        with self.assertRaises(ValueError):comparison.compare(*self.reports,'3'*64,'2'*64,provenance_reader=lambda p:self.proofs[p])
        self.reports[1]=copy.deepcopy(self.reports[0])
        with self.assertRaises(ValueError):self.compare()
    def test_native_outputs_when_present_must_match(self):
        self.reports[0]['NativeBusinessOutputs']={'Version':1,'InputFrames':25,'NativeTrades':0,'RawFrameSha256':'a'*64,'NativePublicationSha256':'c'*64}
        with self.assertRaises(ValueError):self.compare()
        self.reports[1]['NativeBusinessOutputs']={'Version':1,'InputFrames':25,'NativeTrades':0,'RawFrameSha256':'b'*64,'NativePublicationSha256':'c'*64}
        with self.assertRaises(ValueError):self.compare()
        self.reports[1]['NativeBusinessOutputs']={'Version':1,'InputFrames':25,'NativeTrades':0,'RawFrameSha256':'a'*64,'NativePublicationSha256':'c'*64}
        self.assertEqual('EqualReportedOutputs',self.compare()['NativeBusinessParity']['Status'])
    def test_independent_native_proof_is_bound_to_exact_engines_archive_and_window(self):
        data=self.proofs['0'][1]
        native={"Scope":"ActualOriginalBoundedDecoderAndNativeParity_NotFullActorOrFinancialAcceptance",
                "OriginalEngine":data['ReplayExecutable'],"CandidateEngine":self.proofs['1'][1]['ReplayExecutable'],
                "SourceArchive":copy.deepcopy(data['MarketArchives'][0]),"BusinessFrames":25,"BusinessNativeTrades":20,
                "RawFrameSha256":"a"*64,"BusinessRawFrameSha256":"b"*64,"BusinessNativePublicationSha256":"c"*64}
        for key in ['InitialHistoryStartUtc','InitializationPublicationStartUtc','BusinessStartUtc','BusinessExclusiveEndUtc']:native[key]=data[key]
        self.assertEqual('IndependentComponentParity',self.compare(native_parity=native)['NativeBusinessParity']['Status'])
        for field,value in [('BusinessFrames',26),('BusinessStartUtc','2026-11-03T23:05:03Z')]:
            bad=copy.deepcopy(native);bad[field]=value
            with self.subTest(field=field),self.assertRaises(ValueError):self.compare(native_parity=bad)
        bad=copy.deepcopy(native);bad['CandidateEngine']['Sha256']='f'*64
        with self.assertRaises(ValueError):self.compare(native_parity=bad)

    def test_wrong_scope_failed_or_unjoined_reports_rejected(self):
        for key,value in [('Result','Failed'),('StrategyAcceptanceQualified',True),('TerminalPackagesVerified',False)]:
            old=self.reports[1][key];self.reports[1][key]=value
            with self.subTest(key=key),self.assertRaises(ValueError):self.compare()
            self.reports[1][key]=old
        self.reports[1]['OriginalControllerTerminalStatus']['worker']={'Pid':1}
        with self.assertRaises(ValueError):self.compare()


if __name__=='__main__':unittest.main()
