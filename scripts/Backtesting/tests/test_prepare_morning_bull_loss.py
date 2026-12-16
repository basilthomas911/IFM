import datetime as dt,importlib.util,json,tempfile,unittest
from pathlib import Path

D=Path(__file__).resolve().parents[1]
def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
M=load('prepare_loss',D/'Prepare-MorningBullLossQualification.py')
B=load('dbn',D/'Build-ControlledEsDailyFixtures.py')

class Tests(unittest.TestCase):
    def arrange(self,root):
        at=lambda h,m,s=0:dt.datetime(2026,11,4,h,m,s,tzinfo=dt.timezone.utc)
        prefix=B.mbp(at(14,33),6002.5,1)
        header=B.metadata(2,B.ns(at(14,25)),B.ns(at(14,38)))
        profit=root/'SYNTHETIC-profit.dbn';profit.write_bytes(header+prefix+B.mbp(at(14,34),6010.25,2))
        loss=root/'SYNTHETIC-loss.dbn';loss.write_bytes(header+prefix+B.mbp(at(14,33,1),6002.5,2)+B.mbp(at(14,34),5992.25,3))
        historical=root/'historical.json';historical.write_text('{}')
        fixture=root/'fixture.json';fixture.write_text(json.dumps(dict(ValueDate='2026-11-04',HistoricalManifestSha256=M.reference(historical)['Sha256'])))
        source=dict(Contract='ES20261218',ValueDate='2026-11-04',MarketArchives=[M.reference(profit)],ReplayExecutable={'kept':'passed-engine'},BusinessExclusiveEndUtc=at(14,38).isoformat())
        source_path=root/'profit-source.json';source_path.write_text(json.dumps(source))
        settings=dict(QualificationCase='MorningBullProfit.SingleActor.v1',PreparedHistoryFixture=M.reference(fixture),HistoricalManifest=M.reference(historical),FinancialRecipe={'unchanged':True})
        preset=root/'preset.json';preset.write_text(json.dumps(settings))
        case=root/'profit-case.json';case.write_text(json.dumps(dict(Source=M.reference(source_path),Preset=M.reference(preset))))
        source.update(MarketArchives=[M.reference(loss)],BusinessExclusiveEndUtc=at(14,35).isoformat(),ReplayExecutable={'unused':'different-old-engine'})
        loss_path=root/'loss-source.json';loss_path.write_text(json.dumps(source))
        return case,loss_path,settings
    def test_preserves_history_settings_engine_and_prefix(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);case,loss,settings=self.arrange(root);result=M.prepare(case,loss,root/'out')
            actual=json.loads(Path(result['Preset']['Path']).read_text());actual['QualificationCase']=settings['QualificationCase']
            self.assertEqual(actual,settings);self.assertTrue(result['Branch']['PrefixByteIdentical'])
            self.assertEqual(json.loads(Path(result['Source']['Path']).read_text())['ReplayExecutable'],{'kept':'passed-engine'})
            self.assertEqual(result['Expected']['NetPnlUsd'],'-502.00')
            with self.assertRaises(ValueError):M.prepare(case,loss,root/'out')
    def test_changed_prefix_is_rejected_even_with_a_valid_new_archive_hash(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);case,loss,_=self.arrange(root);m=json.loads(loss.read_text());p=Path(m['MarketArchives'][0]['Path'])
            data=bytearray(p.read_bytes());data[144]^=1;p.write_bytes(data);m['MarketArchives']=[M.reference(p)];loss.write_text(json.dumps(m))
            with self.assertRaises(ValueError):M.prepare(case,loss,root/'out')
            self.assertFalse((root/'out').exists())
    def test_changed_pinned_history_is_rejected_before_writing(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);case,loss,_=self.arrange(root);(root/'fixture.json').write_text('{}')
            with self.assertRaises(ValueError):M.prepare(case,loss,root/'out')
            self.assertFalse((root/'out').exists())

if __name__=='__main__':unittest.main()
