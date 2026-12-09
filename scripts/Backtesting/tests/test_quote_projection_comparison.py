"""Synthetic report fixtures verify refusal logic, not actual product parity."""
import importlib.util
import json
from pathlib import Path
import unittest


HERE=Path(__file__).resolve().parent
def load(name,path):
    spec=importlib.util.spec_from_file_location(name,path);value=importlib.util.module_from_spec(spec);spec.loader.exec_module(value);return value
base=load("base_chart_test",HERE/"test_chart_run_comparison.py")
tool=load("projection_compare",HERE.parent/"Compare-QuoteProjectionRuns.py")
rows=load("projection_collect",HERE.parent/"Collect-QuoteProjectionRows.py")


class ProjectionComparisonTests(unittest.TestCase):
    def setUp(self):
        self.fixture=base.CompletedRunComparisonTests();self.fixture.setUp();self.addCleanup(self.fixture.doCleanups)
        f=self.fixture;self.left=f.left;self.right=f.right
        self.before=f.preset;self.after=f.write("candidate.json",{"Fees":2.5,"SlippageTicks":1,"QuoteProjection":{"PolicyVersion":tool.POLICY,"Capacity":512}})
        for report,preset,policy,capacity in ((self.left,self.before,"Immediate.v1",1),(self.right,self.after,tool.POLICY,512)):
            report["Scope"]=tool.SCOPE;report["EvidenceKind"]="SyntheticControlled"
            report["Input"]["StrategyPresetSha256"]=f.sha(preset);report["Output"]["EffectiveSettings"]=json.loads(preset.read_bytes())
            for item in (report["Accepted"],report["Terminal"],report["Output"]["Run"],report["Output"]["Completion"]):
                item.update(RequestSha256="b"*64,TargetRegistrySha256="c"*64)
            result=report["Output"]["Results"];result["ChartsEnabled"]=True
            result["Financial"]["StrategyTrades"][0]["Policy"]="ES.Daily.MorningBull.GuardedEntry.v1"
            result["QuoteProjection"]={"Policy":policy,"Capacity":capacity,"Remaining":False,"NativeAndInlineBrokerEveryRawRecord":True}
            result["Performance"]={"Version":1,"Phase":"ReplayThroughCausalDrain","ReplayWallMilliseconds":100,
                "ProcessCpuMilliseconds":80,"ManagedAllocatedBytes":1000,"ThroughReconciliationAndArchiveWallMilliseconds":120,
                "IncludesConcurrentObserver":True,"ExcludesStartupAndWarmup":True}
        self.proof=f.write("provenance.json",{"Scope":"SyntheticControlledSameSourceProjectionComparison_NotHistoricalReturns",
            "MarketSynthetic":True,"WarmupSynthetic":True,"Dataset":{"Sha256":f.sha(f.source)},
            "OriginalAllRowsSubsequenceSha256":"d"*64,"OriginalAllRowsSha256":"d"*64,
            "OriginalQuoteOnlyBytesSha256":"f"*64,"RetainedOriginalQuoteOnlyBytesSha256":"f"*64,
            "OriginalTradeBytesSha256":"1"*64,"AddedQuoteBytesSha256":"2"*64,
            "OriginalRecords":1710,"OriginalTradeRecords":1706,"OriginalQuoteOnlyRecords":4,
            "AddedQuoteOnlyRecords":10000,"DerivedRecords":11710,"DerivedQuoteOnlyRecords":10004,
            "UnchangedInitializationSeedsDefinitionsCalendarHistory":True})
        def receipt(run,segments):return {"Version":1,"Scope":"ActualOwnedScyllaRawQuoteRows_SyntheticControlled","RunId":run,"Generation":1,
            "RequestSha256":"b"*64,"TargetRegistrySha256":"c"*64,"SourceManifestSha256":f.sha(f.source),
            "RawQuoteRowCount":10785,"ExpectedRawQuoteRowCount":10785,"RawQuoteRowsSha256":"e"*64,"ExpectedRawQuoteRowsSha256":"e"*64,
            "ScannedCompletely":True,"StableDoubleRead":True,"MatchesExpectedNativeRows":True,"ExpectedNativeProofSha256":"3"*64,"SegmentCount":segments}
        self.bq=receipt("left",10785);self.cq=receipt("right",100)
    def compare(self):
        f=self.fixture
        return tool.compare(f.write("left.json",self.left),f.write("right.json",self.right),f.source,self.before,self.after,
            f.write("left-quotes.json",self.bq),f.write("right-quotes.json",self.cq),self.proof,True)
    def test_explicit_synthetic_scope_and_same_rows_with_different_grouping_pass(self):
        actual=self.compare();self.assertTrue(actual["EconomicAndSourceParity"])
        self.assertIn("NotHistoricalReturns",actual["Scope"]);self.assertEqual([10785,100],actual["Segments"])
        self.assertTrue(actual["Contended"])

    def test_subscription_proof_is_required_and_semantic_counts_are_compared(self):
        results=self.right["Output"]["Results"];proof=results.pop("Subscriptions")
        with self.assertRaises(ValueError):self.compare()
        results["Subscriptions"]=proof;proof["PendingHandoffs"]=1
        with self.assertRaises(ValueError):self.compare()
        proof["PendingHandoffs"]=0;proof["ObservedBusinessAuthorities"]+=1
        self.assertFalse(self.compare()["EconomicAndSourceParity"])
    def test_rejected_projection_receipts_are_not_hidden_by_zero_pending_count(self):
        proof=self.right["Output"]["Results"]["Subscriptions"]
        self.assertEqual(0,proof["PendingProjectionEvents"])
        for value in (1,True,-1):
            proof["RejectedProjectionEvents"]=value
            with self.assertRaises(ValueError):self.compare()
        del proof["RejectedProjectionEvents"]
        with self.assertRaises(ValueError):self.compare()

    def test_historical_scope_is_not_relabeled_or_accepted(self):
        self.right["Scope"]="ActualPublicHistoricalWorker"
        with self.assertRaises(ValueError):self.compare()
    def test_failed_stopped_empty_or_unreconciled_report_is_refused(self):
        for target,key,value in ((self.right,"Result","Failed"),(self.right["Terminal"],"Stage","Stopped"),
            (self.right["Output"]["Completion"],"FinancialReconciled",False),
            (self.right["Output"]["Results"]["Financial"],"StrategyTrades",[])):
            before=target[key];target[key]=value
            with self.assertRaises(ValueError):self.compare()
            target[key]=before
    def test_changed_fee_price_quantity_timestamp_and_reserve_are_detected(self):
        financial=self.right["Output"]["Results"]["Financial"]
        fill=financial["StrategyTrades"][0]["OpeningFills"][0]
        for target,key,value in ((fill,"Commission",3),(fill,"Price",6781),(fill,"SignedQuantity",2),
            (fill,"FilledAtUtc","2026-11-04T15:00:00.1234568Z"),(financial,"NetPnlUsd",44)):
            before=target[key];target[key]=value
            if key=="FilledAtUtc":
                self.assertFalse(self.compare()["EconomicAndSourceParity"])
            else:
                with self.assertRaises(ValueError):self.compare()
            target[key]=before
        financial["HeldCapacityRows"]=1
        with self.assertRaises(ValueError):self.compare()
    def test_missing_batch_only_foreign_stale_or_incomplete_quote_receipts_refused(self):
        for key,value in (("Scope","NativeComponentOnly"),("RunId","foreign"),("Generation",2),
            ("RequestSha256","f"*64),("TargetRegistrySha256","f"*64),("StableDoubleRead",False),
            ("ScannedCompletely",False),("RawQuoteRowCount",9999),("RawQuoteRowsSha256","f"*64)):
            before=self.cq[key];self.cq[key]=value
            with self.assertRaises(ValueError):self.compare()
            self.cq[key]=before
    def test_cost_retuning_different_source_and_unknown_results_refused(self):
        f=self.fixture;settings=json.loads(self.after.read_bytes());settings["Fees"]=3
        self.after=f.write("retuned.json",settings);self.right["Input"]["StrategyPresetSha256"]=f.sha(self.after)
        self.right["Output"]["EffectiveSettings"]=settings
        with self.assertRaises(ValueError):self.compare()
    def test_startup_timing_cannot_be_presented_as_replay_duration(self):
        self.right["Output"]["Results"]["Performance"]["ExcludesStartupAndWarmup"]=False
        with self.assertRaises(ValueError):self.compare()

    def test_obsolete_v5_source_counts_or_missing_executable_quote_probes_refused(self):
        proof=json.loads(self.proof.read_bytes())
        for key,value in (("DerivedQuoteOnlyRecords",10000),("DerivedRecords",11706),
                          ("OriginalQuoteOnlyRecords",0),("OriginalQuoteOnlyBytesSha256",None)):
            changed=proof|{key:value};self.proof.write_text(json.dumps(changed))
            with self.subTest(key=key),self.assertRaises(ValueError):self.compare()
        self.proof.write_text(json.dumps(proof))
        self.bq['RawQuoteRowCount']=self.bq['ExpectedRawQuoteRowCount']=10000
        with self.assertRaises(ValueError):self.compare()
    def test_wrong_closed_policy_and_nonzero_fill_economics_are_not_renamed_away(self):
        trade=self.right['Output']['Results']['Financial']['StrategyTrades'][0]
        trade['Policy']='ES.Daily.AfternoonBull.ExtensionFade.v1'
        with self.assertRaises(ValueError):self.compare()
        trade['Policy']='ES.Daily.MorningBull.GuardedEntry.v1'
        self.right['Output']['Results']['Financial']['GrossPnlUsd']=51
        with self.assertRaises(ValueError):self.compare()
    def test_foreign_expected_native_row_proof_refused(self):
        self.cq['ExpectedNativeProofSha256']='f'*64
        with self.assertRaises(ValueError):self.compare()


class StoredRawRowsTests(unittest.TestCase):
    def test_same_raw_rows_digest_is_grouping_independent_and_detects_any_changed_field(self):
        row={key:1 for key in rows.FIELDS};row["bid_price"]=100;row["ask_price"]=101
        one=rows.canonical(row);self.assertEqual(rows.digest_rows([one,one]),rows.digest_rows([one]+[one]))
        for key in rows.FIELDS:
            changed=row|{key:2};self.assertNotEqual(rows.digest_rows([one]),rows.digest_rows([rows.canonical(changed)]))
    def test_raw_quote_target_and_request_authority_cannot_be_borrowed_from_another_run(self):
        from copy import deepcopy
        report={"terminal":{"runid":"owned","generation":1},"output":{"run":{"requestsha256":"a"*64,"targetregistrysha256":"b"*64}}}
        invocation={"Run":{"RequestSha256":"a"*64,"TargetRegistrySha256":"b"*64},"MutableDirectory":"owned-run"}
        target={"RunId":"owned","Generation":1,"MutableDirectory":"owned-run"}
        rows.require_run_target(report,invocation,target)
        for key,value in (("RunId","foreign"),("Generation",2),("MutableDirectory","foreign-run")):
            with self.subTest(key=key),self.assertRaises(ValueError):rows.require_run_target(report,invocation,target|{key:value})
        for key in ("RequestSha256","TargetRegistrySha256"):
            bad=deepcopy(invocation);bad['Run'][key]='f'*64
            with self.subTest(key=key),self.assertRaises(ValueError):rows.require_run_target(report,bad,target)
    def test_canonical_actual_rows_are_retained_exactly_and_never_overwritten(self):
        import tempfile,hashlib
        with tempfile.TemporaryDirectory() as directory:
            path=Path(directory)/'actual.json';row=rows.canonical({key:1 for key in rows.FIELDS})
            scope={'RunId':'00000000-0000-0000-0000-000000000001','Generation':1,'RequestSha256':'a'*64,'TargetRegistrySha256':'b'*64,'SourceManifestSha256':'c'*64,'Contract':'ES20261218','ValueDate':'2026-11-04'}
            receipt=rows.save_actual_rows(path,[row],scope)
            value=json.loads(path.read_bytes());self.assertEqual([row],value['Rows']);self.assertEqual(list(rows.FIELDS),value['Fields'])
            self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),receipt['Sha256'])
            self.assertEqual(rows.digest_rows([row]),value['RawQuoteRowsSha256'])
            with self.assertRaises(FileExistsError):rows.save_actual_rows(path,[row],scope)
            with self.assertRaises(ValueError):rows.save_actual_rows(Path(directory)/'foreign.json',[row],scope|{'SourceManifestSha256':'foreign'})
    def test_actual_cqlsh_nested_owner_presentation_is_decoded_once_without_rewriting_quote_rows(self):
        owner=json.dumps({'Instance':'owned','RunId':'00000000-0000-0000-0000-000000000001','Generation':1,'TargetSha256':'a'*64},separators=(',',':'))
        standard=json.dumps({'owner':owner})
        displayed=standard.replace('\\','\\\\')
        self.assertEqual([{'owner':owner}],rows.parse_cql(displayed+'\n(1 rows)'))
        self.assertEqual([{'owner':owner}],rows.parse_cql(standard+'\n(1 rows)'))
        with self.assertRaises(ValueError):rows.parse_cql(displayed.replace('owner','quote_data',1)+'\n(1 rows)')
    def test_streaming_cql_parser_ignores_presentation_padding_without_changing_source_fields(self):
        row={'quote_count':1,'quote_data':[{'source_sequence':123}]}
        lines=iter(['[json]\n','-'*500+'\n',' '+json.dumps(row)+' '*9000+'\n','(1 rows)\n'])
        self.assertEqual([row],rows.parse_cql_lines(lines))
        with self.assertRaises(ValueError):rows.parse_cql_lines(iter(['x'*(1024*1024+1)]))
    def test_truncated_cql_output_and_unknown_raw_fields_refused(self):
        with self.assertRaises(ValueError):rows.parse_cql('{"quote_data":[]}')
        with self.assertRaises(ValueError):rows.parse_cql('{"quote_data":[]}\n(2 rows)')
        with self.assertRaises(ValueError):rows.canonical({key:1 for key in rows.FIELDS}|{"unknown":1})


if __name__=="__main__":unittest.main()
