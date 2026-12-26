import importlib.util,tempfile,unittest,json
from pathlib import Path
s=importlib.util.spec_from_file_location('review',Path(__file__).with_name('Review-ResearchCorpus.py'));r=importlib.util.module_from_spec(s);s.loader.exec_module(r)
class CorpusReviewTests(unittest.TestCase):
 def test_empty_saved_partition_is_explicitly_not_a_comparison(self):
  self.assertEqual('NoSavedCandidateFieldsToCompare',r.candidate_scope(dict(Status='Passed',Mode='Ticks',Candidates=[]),dict(Comparisons=[],ObservableCandidateFieldsParity='NotQualifiedForScope')))
 def test_nonempty_partition_cannot_hide_missing_evidence(self):
  self.assertEqual('NotQualifiedForScope',r.candidate_scope(dict(Status='Passed',Mode='Ticks',Candidates=[{}]),dict(Comparisons=[],ObservableCandidateFieldsParity='NotQualifiedForScope')))
 def test_empty_partition_cannot_hide_observed_comparison(self):
  with self.assertRaises(AssertionError):r.candidate_scope(dict(Status='Passed',Mode='Ticks',Candidates=[]),dict(Comparisons=[{}]))
 def test_missing_session_cannot_be_full499(self):
  with tempfile.TemporaryDirectory() as d:
   f=Path(d)/'manifest.json';f.write_text(json.dumps(dict(Sessions=[])))
   with self.assertRaises(AssertionError):r.aggregate(f,[],Path(d)/'output.json')
 def test_duplicate_review_cannot_be_full499(self):
  with tempfile.TemporaryDirectory() as d:
   f=Path(d)/'manifest.json';f.write_text(json.dumps(dict(Sessions=[dict(PlanKey=str(i),ValueDate=str(i),Contract='ES') for i in range(499)])));v=Path(d)/'review.json';v.write_text(json.dumps(dict(PlanKey='0',Date='0',FuturesContract='ES')))
   with self.assertRaises(AssertionError):r.aggregate(f,[v]*499,Path(d)/'output.json')
 def test_empty_trade_rosters_require_complete_source(self):
  self.assertEqual('NoTradesInEitherExactRoster',r.trade_scope(dict(LegacyTrades=0,ActualTrades=0,CompleteSourceSession=True),dict(trades=[],observableResearchParity='NotQualifiedForScope')))
  self.assertEqual('NotQualifiedForScope',r.trade_scope(dict(LegacyTrades=0,ActualTrades=0,CompleteSourceSession=False),dict(trades=[],observableResearchParity='NotQualifiedForScope')))
 def test_extra_or_missing_actual_trade_never_classifies_empty(self):
  for left,right in [(0,1),(1,0)]:
   self.assertEqual('UnexplainedMismatch',r.trade_scope(dict(LegacyTrades=left,ActualTrades=right,CompleteSourceSession=True),dict(trades=[],observableResearchParity='UnexplainedMismatch')))
 def test_real_pinned_user_decision_splits_legacy_coverage_only(self):
  path=r.ROOT/'.artifacts/research-parity/full499-current-workflow-coverage-decision-v2.json'
  sha='68ed4ffce20aa850a7889736870656843d779d76ad15852fbbdb298bc12c7288'
  self.assertEqual('LegacyStudyExcluded',r.legacy_coverage(path,sha,'Ticks-0271','2024-12-20','ES20250321')['Scope'])
  self.assertEqual('LegacyEligibleSubset',r.legacy_coverage(path,sha,'Ticks-0259','2024-12-04','ES20241220')['Scope'])
 def test_decision_hash_or_source_scope_cannot_be_substituted(self):
  path=r.ROOT/'.artifacts/research-parity/full499-current-workflow-coverage-decision-v2.json'
  with self.assertRaises(AssertionError):r.legacy_coverage(path,'0'*64,'Ticks-0271','2024-12-20','ES20250321')
  sha='68ed4ffce20aa850a7889736870656843d779d76ad15852fbbdb298bc12c7288'
  with self.assertRaises(AssertionError):r.legacy_coverage(path,sha,'Ticks-0271','2024-12-20','ES20241220')
if __name__=='__main__':unittest.main()
