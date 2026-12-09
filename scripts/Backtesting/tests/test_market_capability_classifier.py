import importlib.util
from pathlib import Path
import copy
import hashlib
import json
import tempfile
import unittest
spec=importlib.util.spec_from_file_location('classifier',Path(__file__).parents[1]/'Classify-MarketDataCapabilities.py');classifier=importlib.util.module_from_spec(spec);spec.loader.exec_module(classifier)
ROOT=Path(__file__).resolve().parents[3]
class MarketCapabilityClassifierTests(unittest.TestCase):
    def contract(self):
        return json.loads((ROOT/'Documents/system/backtesting-inventories/2026-12-07/market-data-contract-reflection.json').read_text())
    def test_exact_overloads_have_different_statuses(self):
        rows=classifier.classify(self.contract(),ROOT)
        streaming=[row for row in rows if row['Signature'].startswith('StartStreamingFuturesTickDataAsync(')]
        self.assertEqual(2,len(streaming))
        self.assertEqual('ImplementedEsDaily',next(row for row in streaming if '(System.String,' in row['Signature'])['ImplementationStatus'])
        self.assertEqual('FailClosedNoCoverage',next(row for row in streaming if 'SubscriptionAcquireRequest' in row['Signature'])['ImplementationStatus'])
        self.assertTrue(all(row['BehaviorQualification']=='SourceReviewed_NotBehaviorallyCertified' for row in rows))
    def test_same_name_new_overload_requires_review(self):
        contract=self.contract();value=copy.deepcopy(contract['Members'][0]);value['Signature']=value['Name']+'(System.Int32)';contract['Members'].append(value)
        with self.assertRaises(ValueError):classifier.classify(contract,ROOT)
    def test_removed_member_requires_review(self):
        contract=self.contract();contract['Members'].pop()
        with self.assertRaises(ValueError):classifier.classify(contract,ROOT)
    def test_changed_owner_source_invalidates_review(self):
        contract={'Members':[{'Kind':'Method','Name':'StartAsync','Signature':'StartAsync()'}],'Properties':[],'AssemblySha256':'fixture'}
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory);(root/'owner.cs').write_text('changed owner')
            review={'Entries':[{'Kind':'Method','Signature':'StartAsync()','SourceFile':'owner.cs','SourceSha256':hashlib.sha256(b'previous owner').hexdigest()}]}
            with self.assertRaises(ValueError):classifier.classify(contract,root,review)
if __name__=='__main__':unittest.main()
