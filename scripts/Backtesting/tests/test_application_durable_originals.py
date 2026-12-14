"""No DB, actors, Docker or lifecycle: bounded original owner-file coverage regressions."""
import importlib.util,json,os,tempfile,unittest,hashlib,re
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
SCRIPTS=Path(__file__).resolve().parents[1]
def load(name,path):
    s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
D=load('durable_originals_tests',SCRIPTS/'BacktestingDurableOriginals.py')
C=load('collector_owner_tests',SCRIPTS/'Collect-BacktestingApplicationOriginals.py')
class DurableOriginalsTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup);self.root=Path(self.temp.name);self.mutable=self.root/'mutable';self.mutable.mkdir();self.out=self.root/'archive';self.out.mkdir()
    def put(self,name,content=b'original-business-receipt'):
        p=self.mutable/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(content);return p
    def route(self,n=0,kind='FuturesRouting',extension='frt'):
        value=f'{n:032x}';return f'owners/AppSettings_{kind}Recovery_Directory/history/{value[:2]}/{value}.{extension}'
    def test_routing_ordered_wal_coverage_markers_and_native_handoffs_all_retained(self):
        names=[self.route(),self.route(1,'FuturesOptionRouting','ort'),'owners/ResidentActorPilots_FuturesItiJournalDirectory/journal.id','owners/ResidentActorPilots_FuturesItiJournalDirectory/0000000000000001.wal','owners/ResidentActorPilots_FuturesItiJournalDirectory/original-source-coverage/'+('a'*32)+'.replay-receipts','owners/ResidentActorPilots_FuturesItiJournalDirectory/prepared-source-coverage/'+('a'*32)+'.replay-receipts','owners/ResidentActorPilots_FuturesItiJournalDirectory/replay-authority/'+('a'*32)+'.replay-authority','es-native-inputs/source-releases/'+('b'*32)+'.replay-receipts','es-native-inputs/capture-checkpoint.json.pending']
        for name in names:self.put(name)
        before=D.inventory(self.mutable,20,1024);r=D.retain(self.mutable,self.out,20,1024,before,C.hashed_copy)
        self.assertEqual(len(names),r['Files']);self.assertTrue(r['EveryOriginalAndCopyHashVerified']);self.assertTrue(r['EOFVerified'])
        for name in names:self.assertEqual((self.mutable/name).read_bytes(),(self.out/'mutable'/name).read_bytes())
    def test_more_than_384_files_uses_streamed_manifest_with_explicit_finite_allowance(self):
        for n in range(400):self.put(self.route(n),b'x')
        with self.assertRaisesRegex(ValueError,'file count'):D.inventory(self.mutable,384,1024)
        before=D.inventory(self.mutable,400,1024);r=D.retain(self.mutable,self.out,400,1024,before,C.hashed_copy)
        self.assertEqual(400,r['Files']);self.assertNotIn('FilesArray',r)
        with Path(r['Path']).open()as f:self.assertEqual(401,sum(1 for _ in f))
    def test_count_bounds_reject_bool_zero_and_unbounded(self):
        for value in [0,-1,True,D.MAX_FILES+1]:
            with self.subTest(value=value),self.assertRaises(ValueError):D.validate_count(value)
    def test_unknown_owner_directory_rejected_without_claiming_coverage(self):
        self.put('owners/UnknownOwner/history/receipt.bin')
        with self.assertRaisesRegex(ValueError,'Unknown owner'):D.inventory(self.mutable,10,1024)
    def test_eod_spool_nested_recovery_files_are_retained_and_hash_verified(self):
        owner='MarketData_FuturesEodHistorySpoolPath'
        names=[f'owners/{owner}/recovery-v1/owner.lock',f'owners/{owner}/writer.lock',f'owners/{owner}/recovery-v1/history/receipt.bin']
        for name in names:self.put(name,b'' if name.endswith('.lock') else b'committed-eod-receipt')
        before=D.inventory(self.mutable,3,1024);result=D.retain(self.mutable,self.out,3,1024,before,C.hashed_copy)
        self.assertEqual(3,result['Files']);self.assertEqual(3,before['CountsByOwner'][owner])
        self.assertTrue(result['EveryOriginalAndCopyHashVerified']);self.assertTrue(result['EOFVerified'])
        for name in names:self.assertEqual((self.mutable/name).read_bytes(),(self.out/'mutable'/name).read_bytes())
    def test_near_named_eod_root_is_rejected_not_silently_omitted(self):
        self.put('owners/MarketData_FuturesEodHistorySpoolPath_foreign/recovery-v1/owner.lock',b'')
        with self.assertRaisesRegex(ValueError,'Unknown owner'):D.inventory(self.mutable,10,1024)
    def test_explicit_owner_inventory_matches_managed_run_binding_except_separate_ledger(self):
        source=(SCRIPTS.parents[1]/'TomasAI.IFM.Application.Api.Server.Core/Hosting/Modes/HistoricalSessionReplay.cs').read_text(encoding='utf-8-sig')
        declaration=source.split('public static readonly string[] OwnerPathKeys = ',1)[1].split('];',1)[0]
        explicit,recovery=declaration.split('..new[]{',1)
        managed=set(re.findall(r'"([^"]+)"',explicit))
        names=re.findall(r'"([^"]+)"',recovery.split('}.Select',1)[0])
        managed.update('AppSettings:'+name+'Recovery:Directory' for name in names)
        self.assertIn('MarketData:FuturesEodHistorySpoolPath',managed)
        self.assertEqual(managed-{'TradeBroker:Emulator:LedgerPath'},set(D.OWNER_KEYS))
        binding=(SCRIPTS.parents[1]/'TomasAI.IFM.Application.Api.Server.Core/Startup/Application/BacktestingRunStoragePaths.cs').read_text(encoding='utf-8-sig')
        self.assertIn('HistoricalSessionReplay.OwnerPathKeys.ToDictionary',binding)
        self.assertIn('result["TradeBroker:Emulator:LedgerPath"] = Path.Combine(root, "emulator-ledger.json")',binding)
    def test_credential_like_file_in_owner_root_refused(self):
        self.put('owners/AppSettings_FuturesRoutingRecovery_Directory/private-token.json')
        with self.assertRaisesRegex(ValueError,'Capability'):D.inventory(self.mutable,10,1024)
    def test_native_release_name_must_match_owning_format(self):
        self.put('es-native-inputs/source-releases/config.json')
        with self.assertRaisesRegex(ValueError,'Unrecognized native'):D.inventory(self.mutable,10,1024)
    def test_reparse_or_symlink_original_refused(self):
        p=self.put(self.route());fake=SimpleNamespace(st_mode=0o100644,st_file_attributes=0x400)
        with patch.object(Path,'lstat',return_value=fake),self.assertRaisesRegex(ValueError,'Reparse'):D.safe(p,self.mutable)
    def test_per_file_limit_preflight_before_any_copy(self):
        self.put(self.route(),b'long')
        with self.assertRaisesRegex(ValueError,'per-file'):D.inventory(self.mutable,10,2)
        self.assertEqual([],list(self.out.iterdir()))
    def test_inventory_growth_is_detected_and_partial_manifest_retained(self):
        self.put(self.route());before=D.inventory(self.mutable,10,1024)
        def copy(*args):
            result=C.hashed_copy(*args);self.put(self.route(99));return result
        with self.assertRaisesRegex(ValueError,'inventory changed'):D.retain(self.mutable,self.out,10,1024,before,copy)
        self.assertTrue((self.out/'durable-original-files.jsonl.partial').exists());self.assertFalse((self.out/'durable-original-files.jsonl').exists())
    def test_copy_tampering_rejected_in_independent_reread(self):
        self.put(self.route());before=D.inventory(self.mutable,10,1024)
        def copy(*args):
            result=C.hashed_copy(*args);Path(result['Copy']).write_bytes(b'tampered');return result
        with self.assertRaisesRegex(ValueError,'digest differs'):D.retain(self.mutable,self.out,10,1024,before,copy)
    def test_create_new_manifest_refuses_overwrite(self):
        self.put(self.route());before=D.inventory(self.mutable,10,1024);D.retain(self.mutable,self.out,10,1024,before,C.hashed_copy)
        with self.assertRaises(FileExistsError):D.retain(self.mutable,self.out,10,1024,before,C.hashed_copy)
    def test_absent_owners_recorded_explicitly_not_invented(self):
        r=D.inventory(self.mutable,10,1024);self.assertEqual(0,r['Files']);self.assertEqual(set(D.OWNER_NAMES),set(r['AbsentOwnerDirectories']))
    def test_allocation_and_manifest_space_counted_separately_from_logical_bytes(self):
        self.put(self.route(),b'x');r=D.inventory(self.mutable,10,1024,65536)
        self.assertEqual(1,r['LogicalBytes']);self.assertEqual(131072,r['EstimatedAllocatedBytes']);self.assertGreater(r['ManifestMaximumBytes'],r['LogicalBytes'])
    def test_default_success_collector_scope_is_not_silently_widened(self):
        self.assertEqual(False,C.archive.__defaults__[-2]);self.assertEqual(384,C.archive.__defaults__[-1]);self.assertEqual(4*C.GIB,C.budgets()['plain'])
    def test_canonical_index_supports_flat_source_count_above_65536_with_bounded_cache(self):
        def records(*args):
            for n in range(70000,0,-1):
                relative=Path('owners/AppSettings_FuturesRoutingRecovery_Directory/pending')/(f'{n:032x}'+'.frt')
                yield self.mutable/relative,relative,SimpleNamespace(st_size=1,st_mtime_ns=2)
        with patch.object(D,'owner_files',side_effect=records):
            previous='';count=0
            for _,relative,_ in D.canonical_files(self.mutable,70000,self.root):
                self.assertLess(previous,relative.as_posix());previous=relative.as_posix();count+=1
        self.assertEqual(70000,count);self.assertEqual([],list(self.root.glob('backtesting-owner-index-*')))
    def manifest_fixture(self):
        self.put(self.route(1));self.put(self.route(2));before=D.inventory(self.mutable,10,1024)
        result=D.retain(self.mutable,self.out,10,1024,before,C.hashed_copy);p=Path(result['Path'])
        return p,before,[json.loads(line)for line in p.read_text().splitlines()]
    def test_duplicate_descriptor_refused_even_with_restamped_manifest_sha(self):
        p,before,rows=self.manifest_fixture();rows[1]=rows[0]
        raw=b''.join((json.dumps(row)+'\n').encode()for row in rows);p.write_bytes(raw)
        with self.assertRaisesRegex(ValueError,'Duplicate or reordered'):D.verify_manifest(p,self.mutable,self.out,before,len(raw),hashlib.sha256(raw).hexdigest())
    def test_descriptor_order_refused_even_with_restamped_manifest_sha(self):
        p,before,rows=self.manifest_fixture();rows[0],rows[1]=rows[1],rows[0]
        raw=b''.join((json.dumps(row)+'\n').encode()for row in rows);p.write_bytes(raw)
        with self.assertRaisesRegex(ValueError,'Duplicate or reordered'):D.verify_manifest(p,self.mutable,self.out,before,len(raw),hashlib.sha256(raw).hexdigest())
    def test_final_manifest_hash_is_independently_recomputed(self):
        p,before,rows=self.manifest_fixture();raw=p.read_bytes()
        with self.assertRaisesRegex(ValueError,'bytes/hash changed'):D.verify_manifest(p,self.mutable,self.out,before,len(raw),'0'*64)
    def test_scratch_headroom_is_checked_before_any_inventory_index(self):
        import uuid
        output={'results':{'requiredprojections':{'sourcesinspected':1,'sourcefence':3}}}
        report={'input':{'sourcemanifestsha256':'a'*64,'strategypresetsha256':'b'*64}}
        fake=(b'{}',report,{},output,{},self.mutable,self.root,None)
        destination=C.C.STATE/'qualification'/('missing-scratch-'+uuid.uuid4().hex)
        with patch.object(C.C,'validate',return_value=fake),patch.object(C,'original_paths',return_value=[]),patch.object(C.C,'read',return_value=b'{"Performance":{}}'),patch.object(C.shutil,'disk_usage',return_value=SimpleNamespace(free=1)),patch.object(C.D,'inventory')as index:
            with self.assertRaisesRegex(ValueError,'before canonical'):C.archive(C.C.STATE/'qualification/report.json','unused',destination,C.budgets(),include_owned_durable_journals=True)
            index.assert_not_called();self.assertFalse(destination.exists())
    def test_timing_scope_requires_both_frozen_source_and_preset(self):
        accepted=dict(runid='run',generation=1,requestsha256='a'*64,targetregistrysha256='b'*64)
        scope=dict(**accepted,sourcemanifestsha256='c'*64,strategypresetsha256='d'*64)
        C.validate_timing_scope(scope,accepted,'c'*64,'d'*64)
        for field in ['sourcemanifestsha256','strategypresetsha256']:
            for mutation in ['e'*64,None]:
                bad=dict(scope);bad[field]=mutation
                with self.subTest(field=field,mutation=mutation),self.assertRaisesRegex(ValueError,'Timing scope'):C.validate_timing_scope(bad,accepted,'c'*64,'d'*64)
if __name__=='__main__':unittest.main()
