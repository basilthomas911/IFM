import importlib.util,json,struct,unittest,os
from pathlib import Path

ROOT=Path(os.environ['IFM_CONTROLLED_ES_EXIT_FIXTURES']) if os.environ.get('IFM_CONTROLLED_ES_EXIT_FIXTURES') else None
spec=importlib.util.spec_from_file_location('author',Path(__file__).parents[1]/'Build-ControlledEsDailyExitMatrix.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)

@unittest.skipIf(ROOT is None, 'Explicit local synthetic exit fixtures required; no downloads')
class V7Invariants(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.cases=json.loads((ROOT/'CONTROLLED-NOT-HISTORICAL.json').read_bytes())
    def test_exact_twelve_case_matrix_is_explicitly_synthetic_and_unchanged_policy(self):
        self.assertEqual(12,len(self.cases))
        self.assertEqual(12,len({e['Scenario'] for e in self.cases}))
        for e in self.cases:
            self.assertTrue(e['MarketSynthetic']);self.assertFalse(e['PolicyRetuned']);self.assertFalse(e['Activated'])
            self.assertEqual(50000,e['CapitalUsd']);self.assertFalse(e['PaidData']);self.assertFalse(e['LiveOrders'])
        self.assertEqual({'target','stop','flatten'},{e['Exit'] for e in self.cases if e['Late']})
    def test_preserved_original_prefix_and_reference_contract_are_byte_exact(self):
        import datetime as dt,hashlib
        for e in self.cases:
            data=json.loads(Path(e['Dataset']['Path']).read_bytes());old=json.loads(Path(e['OriginalDataset']['Path']).read_bytes())
            self.assertEqual({k:v for k,v in old.items() if k not in ['MarketArchives','BusinessExclusiveEndUtc']},
                             {k:v for k,v in data.items() if k not in ['MarketArchives','BusinessExclusiveEndUtc']})
            new=m.rows(Path(e['Market']['Path']))
            oldrows=m.rows(Path(old['MarketArchives'][0]['Path']))
            n=e['PreservedPrefixRows'];self.assertEqual(oldrows[:n],new[:n])
            self.assertEqual(e['PreservedPrefixSha256'],hashlib.sha256(b''.join(new[:n])).hexdigest())
    def test_order_mapping_tick_grid_and_quote_only_probes(self):
        for e in self.cases:
            rows=m.rows(Path(e['Market']['Path']));prior=0
            for row in rows:
                available=struct.unpack_from('<Q',row,32)[0]
                self.assertGreater(available,prior);prior=available
                self.assertEqual((1,10252),struct.unpack_from('<HI',row,2))
                bid,ask=struct.unpack_from('<qq',row,48);self.assertEqual(250000000,ask-bid)
                self.assertEqual(0,bid%250000000)
                if row[28]!=ord('T'):self.assertEqual((0,0),struct.unpack_from('<qI',row,16))
            self.assertEqual(e['MarketRecords'],len(rows))
    def test_reauthoring_uses_generator_and_reproduces_every_market_byte(self):
        import tempfile
        source=Path(self.cases[0]['OriginalDataset']['Path']).parents[1]
        with tempfile.TemporaryDirectory(prefix='ifm-synthetic-exit-invariants-') as temporary:
            reproduced=m.author(source,Path(temporary)/'new-evidence')
            self.assertEqual([(e['Scenario'],e['Market']['Sha256']) for e in self.cases],
                             [(e['Scenario'],e['Market']['Sha256']) for e in reproduced])

    def test_late_window_uses_standard_time_not_a_summer_fixed_offset(self):
        import datetime as dt
        for e in self.cases:
            instant=dt.datetime.fromisoformat(e['DeclaredEntryUtc'])
            # 2026-11-04 is after the actual November DST transition.
            # The C# preflight independently checks this using TimeZoneInfo.
            if e['Late']:
                self.assertEqual(20,instant.hour)
                self.assertEqual(7200,e['LateStructuralShiftSeconds'])
            elif e['BaseKind']=='bear-extension':self.assertEqual(18,instant.hour)

    def test_new_output_refuses_existing_evidence(self):
        with self.assertRaises(FileExistsError):m.author(ROOT,ROOT)

if __name__=='__main__':unittest.main()
