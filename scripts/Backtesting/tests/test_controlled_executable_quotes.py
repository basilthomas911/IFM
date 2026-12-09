"""Offline synthetic derivative invariants; no provider/database/order access."""
import importlib.util
import json
import os
from pathlib import Path
import tempfile
import unittest

spec=importlib.util.spec_from_file_location('executable',Path(__file__).resolve().parents[1]/'Build-ControlledExecutableQuotes.py')
builder=importlib.util.module_from_spec(spec);spec.loader.exec_module(builder)

class ExecutableQuoteTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        root=os.environ.get('IFM_CONTROLLED_ES_EXECUTABLE_FIXTURES')
        if not root: raise unittest.SkipTest('Explicit synthetic v6 fixture root required')
        cls.root=Path(root)
        cls.entries=json.loads((cls.root/'CONTROLLED-NOT-HISTORICAL.json').read_bytes())

    def test_all_original_rows_and_trade_bytes_are_exactly_preserved(self):
        for entry in self.entries:
            old=json.loads(Path(entry['OriginalDataset']['Path']).read_bytes())
            new=json.loads(Path(entry['Dataset']['Path']).read_bytes())
            h1,original=builder.common.records(Path(old['MarketArchives'][0]['Path']).read_bytes())
            h2,derived=builder.common.records(Path(new['MarketArchives'][0]['Path']).read_bytes())
            self.assertEqual(h1,h2)
            self.assertEqual(original,[r for r in derived if builder.common.trade(r)])
            self.assertEqual(len(derived)-len(original),entry['AddedQuoteOnlyRecords'])
            self.assertEqual({k:v for k,v in old.items() if k!='MarketArchives'}, {k:v for k,v in new.items() if k!='MarketArchives'})

    def test_every_probe_is_quote_only_fresh_bounded_and_executable_for_both_sides(self):
        for entry in self.entries:
            _,rows=builder.common.records(Path(entry['Market']['Path']).read_bytes())
            quotes=[r for r in rows if not builder.common.trade(r)]
            self.assertEqual(len(quotes),len(entry['QuoteProbes']))
            for row,probe in zip(quotes,entry['QuoteProbes']):
                self.assertEqual(row[28:30],b'MN')
                self.assertEqual(builder.common.receive(row),probe['ReceiveNs'])
                self.assertIn(probe['EventNs']-probe['KnotEventNs'],(20_000_000,40_000_000))
                self.assertEqual(probe['Ask']-probe['Bid'],.25)
                if probe['Direction']=='down-one-tick': self.assertEqual(probe['Ask'],probe['OriginalBid'])
                else: self.assertEqual(probe['Bid'],probe['OriginalAsk'])

    def test_original_references_and_hashes_still_match_and_overwrite_is_refused(self):
        for entry in self.entries:
            for key in ('OriginalDataset','OriginalMarket','Dataset','Market'):
                self.assertEqual(builder.common.ref(Path(entry[key]['Path'])),entry[key])
        with self.assertRaises(FileExistsError): builder.author(self.root,self.root)

if __name__=='__main__':unittest.main()
