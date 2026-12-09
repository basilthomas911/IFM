import importlib.util
from pathlib import Path
import tempfile
import unittest
from collections import Counter

spec=importlib.util.spec_from_file_location('guard',Path(__file__).parents[1]/'Verify-SharedReplayClockSources.py');guard=importlib.util.module_from_spec(spec);spec.loader.exec_module(guard)
class ReplayClockGuardTests(unittest.TestCase):
    def sites(self,code):
        with tempfile.TemporaryDirectory() as directory:
            root=Path(directory);folder=root/'TomasAI.IFM.Shared.Example';folder.mkdir();(folder/'Source.cs').write_text(code)
            return guard.collect(root)
    def register(self,sites):
        counts=Counter(x['Key'] for x in sites)
        return {'Scope':'Controlled parser fixture only','Entries':[dict(s,Role='StoredOriginForwarding' if s['Kind']=='OriginGetter' else 'PhysicalDeadline',Reason='Explicit controlled regression fixture',Count=counts[s['Key']]) for s in {s['Key']:s for s in sites}.values()]}
    def test_direct_new_business_clock_is_rejected(self):
        with self.assertRaises(ValueError):guard.verify(self.sites('class C { object Value => DateTime.UtcNow; }'),{'Scope':'fixture','Entries':[]})
    def test_exact_reviewed_physical_site_is_allowed_and_count_change_is_rejected(self):
        code='class C { object Value => TimeProvider.System; }';s=self.sites(code);r=self.register(s);self.assertEqual(1,guard.verify(s,r)['ReviewedSites'])
        with self.assertRaises(ValueError):guard.verify(self.sites(code+'\n'+code),r)
    def test_computed_origin_is_rejected_even_with_mislabelled_review(self):
        s=self.sites('class C { MessageOrigin Origin => MessageOrigin.Capture(TimeProvider.System); }')
        with self.assertRaises(ValueError):guard.verify(s,self.register(s))
    def test_stored_origin_forwarding_is_allowed(self):
        s=self.sites('class C { MessageOrigin? Origin => _payload.Origin; }');self.assertEqual(1,guard.verify(s,self.register(s))['ReviewedSites'])
    def test_comments_do_not_add_sites_and_url_cannot_hide_following_clock(self):
        code='class C { string Url="https://test"; object Value => DateTime.UtcNow; /* DateTime.Now */ } // DateTime.Today'
        s=self.sites(code);self.assertEqual(['DateTime.UtcNow'],[x['Expression'] for x in s])
    def test_multiline_comment_preserves_source_line(self):
        s=self.sites('/* DateTime.Now\n DateTime.Now */\nclass C { object Value => DateTime.UtcNow; }');self.assertEqual(3,s[0]['Line'])
    def test_interpolated_expression_remains_visible(self):
        self.assertEqual('DateTime.UtcNow',self.sites('class C { string Value => $"{DateTime.UtcNow}"; }')[0]['Expression'])
    def test_statement_body_origin_cannot_sample_injected_clock(self):
        s=self.sites('class C { MessageOrigin Origin { get { var at=clock.GetUtcNow(); return Capture(at); } } }')
        with self.assertRaises(ValueError):guard.verify(s,self.register(s))
    def test_removed_review_fails(self):
        s=self.sites('class C { object Value => TimeProvider.System; }')
        with self.assertRaises(ValueError):guard.verify([],self.register(s))
if __name__=='__main__':unittest.main()
