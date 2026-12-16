import importlib.util,json,struct,tempfile,unittest
from pathlib import Path

S=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('builder',S/'Build-ControlledEsDailyFixtures.py')
B=importlib.util.module_from_spec(spec);spec.loader.exec_module(B)

class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.directory=tempfile.TemporaryDirectory()
        cls.receipt=B.author({},Path(cls.directory.name),'morning-bear')
    @classmethod
    def tearDownClass(cls):cls.directory.cleanup()
    def test_bearish_warmup_has_real_wide_range_and_exact_second_aggregates(self):
        r=self.receipt
        minutes=Path(r['Warmup']['Path']).read_bytes()[128:]
        seconds=Path(r['SecondWarmup']['Path']).read_bytes()[128:]
        rows=[struct.unpack('<BBHIQqqqqQ',seconds[i:i+56]) for i in range(0,len(seconds),56)]
        minute_map={row[4]:row[5:] for row in (struct.unpack('<BBHIQqqqqQ',minutes[i:i+56]) for i in range(0,len(minutes),56))}
        for start in range(0,len(rows),60):
            group=rows[start:start+60];expected=minute_map[group[0][4]]
            actual=(group[0][5],max(r[6] for r in group),min(r[7] for r in group),group[-1][8],sum(r[9] for r in group))
            self.assertEqual(expected,actual);self.assertEqual(12*B.SCALE,actual[1]-actual[2])
        self.assertGreater(rows[0][8],rows[-1][8])
    def test_declared_morning_bear_threshold_crossing_and_extension(self):
        self.assertEqual([(14,30,0,6000),(14,31,0,6015.25),(14,32,0,6000),(14,33,0,5992.5),(14,34,0,5984.5)],B.scenario_knots('morning-bear'))
        source=json.loads(Path(self.receipt['Dataset']['Path']).read_bytes())
        self.assertEqual('2026-11-04T14:35:00+00:00',source['BusinessExclusiveEndUtc'])

if __name__=='__main__':unittest.main()
