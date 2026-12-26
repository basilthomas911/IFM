import csv,io,pathlib,struct,sys,unittest
sys.path.insert(0,str(pathlib.Path(__file__).parent))
from source_coverage import select,match_streams
HEADER="event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action\n"
class SourceCoverageTests(unittest.TestCase):
 def test_source_selection_uses_only_available_exact_daily_plans(self):
  def p(date,key,**kw):return dict(Mode="Ticks",Raw=True,Daily=True,FirstDate=date,LastDate=date,Key=key,**kw)
  plans=[p("2026-11-02","older"),p("2026-11-03","selected"),p("2026-11-04","future")]
  result,count=select(plans,{"2026-11-02","2026-11-03"});self.assertEqual(result["Key"],"selected");self.assertEqual(count,2)
 def test_ambiguous_source_is_not_resolved_by_accepted_membership(self):
  a=dict(Mode="Ticks",Raw=True,Daily=True,FirstDate="2026-11-03",LastDate="2026-11-03");self.assertRaises(ValueError,select,[a,a],{"2026-11-03"})
 def test_equal_time_distinct_rows_and_original_size_are_retained(self):
  text=HEADER+"1000,1005,10,6000.25,2,10252,1,0,84\n1000,1006,11,6000.50,3,10252,1,0,84\n";raw=struct.pack("<qi",1000,24001)+struct.pack("<qi",1000,24002)
  v=match_streams(io.StringIO(text),io.BytesIO(raw));self.assertEqual(v["OriginalRows"],2);self.assertEqual(v["EqualTimestampRowsRetained"],1);self.assertEqual(v["TotalObservedSize"],5)
 def test_price_ordinal_extra_or_missing_raw_row_cannot_match(self):
  text=HEADER+"1000,1005,10,6000.25,2,10252,1,0,84\n"
  for raw in [b"",struct.pack("<qi",1000,24002),struct.pack("<qi",1000,24001)+b"x"]:
   with self.assertRaises(ValueError):match_streams(io.StringIO(text),io.BytesIO(raw))
if __name__=="__main__":unittest.main()
