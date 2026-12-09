"""Binary offline authoring checks; no provider, actors or database execution."""
import datetime as dt
import importlib.util
import json
import struct
from pathlib import Path
import tempfile
import unittest

HERE=Path(__file__).resolve().parents[1]
def load(name,file):
    spec=importlib.util.spec_from_file_location(name,HERE/file);value=importlib.util.module_from_spec(spec);spec.loader.exec_module(value);return value
builder=load("pair_builder","Build-QuoteProjectionComparisonFixture.py")
original=load("original_builder","Build-ControlledEsDailyFixtures.py")


class QuoteFixtureTests(unittest.TestCase):
    def setUp(self):
        temporary=tempfile.TemporaryDirectory();self.addCleanup(temporary.cleanup);self.root=Path(temporary.name)
        start=dt.datetime(2026,11,4,14,25,tzinfo=dt.timezone.utc)
        records=[original.mbp(start+dt.timedelta(milliseconds=20),6000,1),original.mbp(start+dt.timedelta(seconds=1),6000,2),original.mbp(start+dt.timedelta(seconds=2),6001,3)]
        self.raw=original.metadata(2,original.ns(start),original.ns(start+dt.timedelta(seconds=3)))+b"".join(records)
        archive=self.root/"original.dbn";archive.write_bytes(self.raw)
        self.dataset=self.root/"dataset.json";self.settings=self.root/"preset.json"
        self.document={"BusinessStartUtc":(start+dt.timedelta(milliseconds=100)).isoformat(),"BusinessExclusiveEndUtc":(start+dt.timedelta(seconds=3)).isoformat(),
            "MarketArchives":[builder.ref(archive)|{"SourceId":"control","NativeSource":1}],"Warmup":{"MustRemain":"exact"},"InitialHistoryStartUtc":start.isoformat()}
        self.dataset.write_text(json.dumps(self.document));self.settings.write_text('{"Costs":2.5,"Slippage":1}')
        self.provenance=self.root/"fixture-provenance-v1.json"
        self.proof={"Dataset":builder.ref(self.dataset),"MarketSynthetic":True,"WarmupSynthetic":True,"Scenario":"morning-bull"}
        self.provenance.write_text(json.dumps(self.proof))
    def test_all_original_bytes_and_trades_survive_and_added_quotes_are_in_business_range(self):
        output=self.root/"new";proof=builder.author(self.dataset,self.settings,output)
        dataset=json.loads(Path(proof["Dataset"]["Path"]).read_bytes());header,rows=builder.records(Path(proof["Market"]["Path"]).read_bytes())
        original_header,original_rows=builder.records(self.raw)
        self.assertEqual(header,original_header);self.assertEqual(rows[:1]+rows[10001:],original_rows)
        self.assertEqual([row for row in rows if builder.trade(row)],original_rows)
        added=rows[1:10001];start=builder.nanos(builder.instant(dataset["BusinessStartUtc"]))
        self.assertTrue(all(not builder.trade(row) and builder.receive(row)>=start for row in added))
        self.assertLess(builder.receive(added[-1])-builder.receive(added[0]),1000000)
        self.assertLess(builder.receive(added[-1]),builder.receive(original_rows[1]))
        self.assertEqual(self.document["Warmup"],dataset["Warmup"])
        self.assertEqual(self.settings.read_bytes(),Path(proof["BaselinePreset"]["Path"]).read_bytes())
        candidate=json.loads(Path(proof["CandidatePreset"]["Path"]).read_bytes());candidate.pop("QuoteProjection")
        self.assertEqual(json.loads(self.settings.read_bytes()),candidate)
        self.assertFalse(proof["Activated"]);self.assertFalse(proof["FullHostParityQualified"])
    def test_unlabelled_source_or_modified_original_identity_refused(self):
        self.proof["MarketSynthetic"]=False;self.provenance.write_text(json.dumps(self.proof))
        with self.assertRaises(ValueError):builder.author(self.dataset,self.settings,self.root/"rejected")
        self.proof["MarketSynthetic"]=True;self.proof["Dataset"]["Sha256"]="f"*64;self.provenance.write_text(json.dumps(self.proof))
        with self.assertRaises(ValueError):builder.author(self.dataset,self.settings,self.root/"rejected")
    def test_existing_output_and_unbounded_prefix_refused_without_overwrite(self):
        output=self.root/"existing";output.mkdir();sentinel=output/"keep";sentinel.write_bytes(b"original")
        with self.assertRaises(FileExistsError):builder.author(self.dataset,self.settings,output)
        self.assertEqual(b"original",sentinel.read_bytes())
        with self.assertRaises(ValueError):builder.author(self.dataset,self.settings,self.root/"large",10001)

    def test_v6_existing_four_executable_quotes_survive_and_engine_is_shared(self):
        header,rows=builder.records(self.raw)
        quotes=[]
        for trade_row in rows[1:]:
            for offset in (20_000_000,40_000_000):
                quote=bytearray(trade_row);quote[28]=ord('M');quote[29]=ord('N')
                struct.pack_into('<Q',quote,8,struct.unpack_from('<Q',quote,8)[0]+offset)
                struct.pack_into('<Q',quote,32,builder.receive(quote)+offset)
                struct.pack_into('<qI',quote,16,0,0);quotes.append(bytes(quote))
        original_rows=[rows[0],rows[1],*quotes[:2],rows[2],*quotes[2:]]
        Path(self.document['MarketArchives'][0]['Path']).write_bytes(header+b''.join(original_rows))
        self.document['MarketArchives'][0].update(builder.ref(Path(self.document['MarketArchives'][0]['Path'])))
        self.document['ReplayExecutable']={'Path':'old','Bytes':1,'Sha256':'a'*64}
        self.dataset.write_text(json.dumps(self.document));self.proof['Dataset']=builder.ref(self.dataset)
        self.provenance.write_text(json.dumps(self.proof))
        engine=self.root/'candidate.exe';engine.write_bytes(b'explicit-test-engine')
        proof=builder.author(self.dataset,self.settings,self.root/'v6',10000,engine,builder.sha(engine.read_bytes()))
        _,derived_rows=builder.records(Path(proof['Market']['Path']).read_bytes())
        self.assertEqual(original_rows,derived_rows[:1]+derived_rows[10001:])
        self.assertEqual(4,proof['OriginalQuoteOnlyRecords']);self.assertEqual(10004,proof['DerivedQuoteOnlyRecords'])
        self.assertEqual(proof['OriginalQuoteOnlyBytesSha256'],proof['RetainedOriginalQuoteOnlyBytesSha256'])
        self.assertEqual(builder.sha(b''.join(quotes)),proof['OriginalQuoteOnlyBytesSha256'])
        actual=json.loads(Path(proof['Dataset']['Path']).read_bytes())
        self.assertEqual(builder.ref(engine),actual['ReplayExecutable'])
        self.assertEqual(proof['PairedReplayExecutable'],actual['ReplayExecutable'])
        self.assertEqual(self.document['Warmup'],actual['Warmup'])

    def test_partial_or_changed_engine_identity_rejected_before_output(self):
        engine=self.root/'candidate.exe';engine.write_bytes(b'engine')
        for path,digest in ((engine,None),(None,'a'*64),(engine,'a'*64)):
            with self.assertRaises(ValueError):builder.author(self.dataset,self.settings,self.root/'bad',2,path,digest)
            self.assertFalse((self.root/'bad').exists())


if __name__=="__main__":unittest.main()
