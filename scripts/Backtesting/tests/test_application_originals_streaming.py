import base64,copy,gzip,hashlib,importlib.util,io,json,tempfile,unittest
from pathlib import Path
from unittest.mock import patch
SCRIPT_DIRECTORY=Path(__file__).resolve().parents[1]
FIXTURES=Path(__file__).resolve().parent/'fixtures'
spec=importlib.util.spec_from_file_location('fullcollector',SCRIPT_DIRECTORY/'Collect-BacktestingApplicationOriginals.py');C=importlib.util.module_from_spec(spec);spec.loader.exec_module(C)
T={'PostgresDatabase':'owned','RuntimePrincipal':'restricted'}
def rows():
    payload=b'authentic encoded bytes\x00';h=hashlib.sha256(payload).hexdigest()
    b=dict(Kind='Bounds',Database='owned',Role='restricted',SourceFence=3,SourceCount=1,CommandCount=1,ProjectorStateCount=1,OutboxCount=1,JournalCount=0,BalanceCount=0,CapacityCount=0,SourcePayloadBytes=len(payload),CommandPayloadBytes=len(payload),OutboxPayloadBytes=len(payload))
    def p(kind):return dict(Kind=kind,PayloadBytes=len(payload),PayloadSha256=h,PayloadBase64=base64.b64encode(payload).decode())
    source=p('OriginalSource');source['EventId']=3
    command=p('OriginalCommand');command['StoredPayloadSha256']=h
    return [b,source,command,dict(Kind='ExactCurrentProjectorState'),p('OriginalOutbox'),dict(Kind='End',SourceFence=3)]
class Tests(unittest.TestCase):
    def run_stream(self,r,**budget):
        raw=b''.join(json.dumps(x).encode()+b'\n'for x in r)
        class OnlyBounded(io.BytesIO):
            def readline(self,size=-1):
                if size<0:raise AssertionError('Unbounded read')
                return super().readline(size)
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'original.gz';result=C.stream_export(OnlyBounded(raw),p,T,1,3,C.budgets(**budget));self.assertEqual(raw,gzip.decompress(p.read_bytes()));return result
    def test_streamed_exact_original_bytes_and_two_hash_domains(self):
        result=self.run_stream(rows());self.assertEqual(1,result['Counts']['OriginalCommand']);self.assertNotEqual(result['UncompressedSha256'],result['CompressedSha256'])
    def test_truncation_footer_and_counts_fail(self):
        for mutate in [lambda r:r[:-1],lambda r:r[:2]+r[3:],lambda r:r+[r[-1]]]:
            with self.subTest(mutate=mutate),self.assertRaises(ValueError):self.run_stream(mutate(rows()))
    def test_tamper_payload_stored_command_hash_and_length_fail(self):
        for index,key,value in [(1,'PayloadSha256','0'*64),(2,'StoredPayloadSha256','0'*64),(4,'PayloadBytes',1)]:
            r=rows();r[index][key]=value
            with self.subTest(key=key),self.assertRaises(ValueError):self.run_stream(r)
    def test_wrong_actual_target_role_fence_and_source_order_fail(self):
        for key,value in [('Database','foreign'),('Role','admin'),('SourceFence',4),('SourceCount',2)]:
            r=rows();r[0][key]=value
            with self.subTest(key=key),self.assertRaises(ValueError):self.run_stream(r)
        r=rows();r[1]['EventId']=4
        with self.assertRaises(ValueError):self.run_stream(r)
    def test_plain_compressed_line_limits_fail(self):
        for budget in [dict(plain=10),dict(compressed=10),dict(line=10)]:
            with self.subTest(budget=budget),self.assertRaises(ValueError):self.run_stream(rows(),**budget)
    def test_declared_hard_budget_and_audit_source_bound_fail(self):
        for budget in [dict(plain=257*C.GIB),dict(compressed=129*C.GIB),dict(file=13*C.GIB),dict(line=33*1024**2)]:
            with self.assertRaises(ValueError):C.budgets(**budget)
        for count in [0,4194305,True]:
            with self.assertRaises(ValueError):C.Validator(T,count,3)
    def test_refuses_unjoined_or_wrong_target_before_creating_output_or_process(self):
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'new'
            for reason in ['Actual worker not joined','Owned target differs']:
                with patch.object(C.C,'inside',side_effect=lambda path,root:Path(path)),patch.object(C.C,'validate',side_effect=ValueError(reason)),patch.object(C.subprocess,'Popen')as process:
                    with self.assertRaises(ValueError):C.archive(Path(d)/'report',str(__import__('uuid').uuid4()),p,C.budgets())
                    process.assert_not_called();self.assertFalse(p.exists())
    def test_actual_capture_boundary_password_env_only_and_process_joined(self):
        class Input(io.BytesIO):
            def close(self):self.saved=self.getvalue();super().close()
        class Process:
            def __init__(self):self.stdin=Input();self.stdout=io.BytesIO(b''.join(json.dumps(x).encode()+b'\n'for x in rows()));self.killed=False
            def poll(self):return 0
            def wait(self,timeout):return 0
            def kill(self):self.killed=True
        process=Process();metadata={'Secrets':{'pg':'synthetic-private-secret'}}
        with tempfile.TemporaryDirectory()as d,patch.object(C,'owned_context',return_value=(T,metadata)),patch.object(C.C,'read',return_value=json.dumps({'Baseline':{'Ledger':{'Book':{'BookId':1}},'Fund':{'FundId':2},'Portfolio':{'PortfolioId':3}}}).encode()),patch.object(C.subprocess,'Popen',return_value=process)as boundary:
            actual=C.capture_pg({},Path(d),{}, {'results':{'requiredprojections':{'sourcefence':3,'sourcesinspected':1}}},Path(d),None,C.budgets(),30,10)
            args=boundary.call_args.args[0];options=boundary.call_args.kwargs
            self.assertNotIn('synthetic-private-secret',' '.join(args));self.assertEqual('synthetic-private-secret',options['env']['PGPASSWORD']);self.assertIn('ON_ERROR_STOP=1',args)
            self.assertIn(b'REPEATABLE READ READ ONLY',process.stdin.saved);self.assertTrue(actual['ExactCountsAndPayloadsVerified']);self.assertFalse(process.killed)
            self.assertTrue((Path(d)/'owned-pg-original.jsonl.gz').exists());self.assertFalse((Path(d)/'owned-pg-original.jsonl.gz.partial').exists())
    def test_failed_stream_preserves_partial_and_create_new_refuses_overwrite(self):
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'evidence.partial'
            with self.assertRaises(ValueError):C.stream_export(io.BytesIO(b'{"Kind":"Bounds"}'),p,T,1,3,C.budgets())
            self.assertTrue(p.exists());before=p.read_bytes()
            with self.assertRaises(FileExistsError):C.stream_export(io.BytesIO(b''),p,T,1,3,C.budgets())
            self.assertEqual(before,p.read_bytes())
    def test_defaults_unchanged_and_explicit_higher_finite_caps(self):
        default=C.budgets();self.assertEqual(4*C.GIB,default['plain']);self.assertEqual(2*C.GIB,default['compressed']);self.assertEqual(12*C.GIB,default['originals']);self.assertEqual(8*C.GIB,default['reserve'])
        large=C.budgets(plain=256*C.GIB,compressed=128*C.GIB);self.assertEqual(256*C.GIB,large['plain'])
    def test_archive_root_exact_allowlist_and_child_fence(self):
        self.assertEqual(C.C.STATE/'qualification',C.validated_archive_root(C.C.STATE/'qualification'))
        self.assertEqual(Path('C:/repos/IFM/.test-results/backtesting-originals').resolve(),C.validated_archive_root('C:/repos/IFM/.test-results/backtesting-originals'))
        for root in ['C:/repos/IFM/.test-results','E:/IFM/Backtesting','C:/repos/IFM/.test-results/backtesting-originals/child','C:/elsewhere']:
            with self.subTest(root=root),self.assertRaises(ValueError):C.validated_archive_root(root)
        with patch.object(C.C,'validate')as validator:
            with self.assertRaises(ValueError):C.archive(C.C.STATE/'qualification/report.json','unused',C.C.STATE/'runs/foreign',C.budgets())
            validator.assert_not_called()
    def test_deadline_ordering_and_six_hour_hard_limit(self):
        C.validate_deadlines(1800,120);C.validate_deadlines(21600,21599)
        for outer,statement in [(21601,120),(1800,1800),(1800,1801),(29,1),(1800,0),(True,1),(1800,True)]:
            with self.subTest(outer=outer,statement=statement),self.assertRaises(ValueError):C.validate_deadlines(outer,statement)
    def test_selected_sql_statement_budget_is_explicit_and_read_only(self):
        sql=C.sql_for(99,1,2,3,3600);self.assertIn("statement_timeout='3600000'",sql);self.assertIn('REPEATABLE READ READ ONLY',sql)
        self.assertIn("statement_timeout='120000'",C.sql_for(99,1,2,3))
    def test_sql_is_readonly_bounded_original_sources_commands_and_no_mutation(self):
        sql=C.sql_for(99,1,2,3)
        self.assertIn('REPEATABLE READ READ ONLY',sql);self.assertIn('LIMIT 4194305',sql);self.assertIn('commandpayloadsha256',sql);self.assertIn("'End'",sql)
        self.assertNotIn('eventstreamname',sql)
        for word in ['INSERT ','UPDATE ','DELETE ','DROP ']:self.assertNotIn(word,sql)
class XZTests(unittest.TestCase):
    def raw(self):return b''.join(json.dumps(x).encode()+b'\n'for x in rows())
    def test_gzip_default_exact_v2_byte_compatibility(self):
        fixture=FIXTURES/'application-originals-v2-default.jsonl.gz'
        proof=json.loads((FIXTURES/'application-originals-v2-default-proof.json').read_text())
        self.assertEqual('gzip',C.stream_export.__defaults__[-1])
        self.assertEqual(proof['CompressedSha256'],hashlib.sha256(fixture.read_bytes()).hexdigest())
        self.assertEqual(self.raw(),gzip.decompress(fixture.read_bytes()))
        with tempfile.TemporaryDirectory()as d:
            second=Path(d)/'repo.gz';raw=self.raw()
            new_result=C.stream_export(io.BytesIO(raw),second,T,1,3,C.budgets())
            self.assertEqual(fixture.read_bytes(),second.read_bytes())
            for key in ['Counts','PayloadBytes','UncompressedBytes','UncompressedSha256','CompressedBytes','CompressedSha256']:self.assertEqual(proof['Result'][key],new_result[key])
            self.assertEqual('gzip',new_result['Compression']['Format'])
    def test_xz_full_stream_exact_roundtrip_and_metadata(self):
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'original.xz';raw=self.raw();result=C.stream_export(io.BytesIO(raw),p,T,1,3,C.budgets(),'xz')
            self.assertEqual(raw,C.lzma.decompress(p.read_bytes()))
            self.assertEqual(dict(Format='xz',Algorithm='LZMA2',Preset=1,DictionaryBytes=4*1024**2,Check='CRC64',DecoderMemoryLimitBytes=64*1024**2,InputChunkBytes=1024**2,MaximumDecodedChunkBytes=1024**2),result['Compression'])
    def test_xz_corruption_truncation_and_trailing_bytes_rejected(self):
        raw=self.raw();packed=C.lzma.compress(raw,format=C.lzma.FORMAT_XZ,check=C.lzma.CHECK_CRC64,filters=[{'id':C.lzma.FILTER_LZMA2,'preset':1,'dict_size':C.XZ_DICTIONARY_BYTES}])
        changed=bytearray(packed);changed[len(changed)//2]^=8
        for data in [bytes(changed),packed[:-12],packed+b'foreign',packed+packed]:
            with self.subTest(bytes=len(data)),tempfile.TemporaryDirectory()as d:
                p=Path(d)/'corrupt.xz';p.write_bytes(data)
                with self.assertRaises((ValueError,C.lzma.LZMAError)):C.verify_compressed(p,'xz',C.budgets(),len(raw),hashlib.sha256(raw).hexdigest())
    def test_xz_jsonl_footer_payload_and_budget_fail_closed(self):
        for data,budget in [(rows()[:-1],C.budgets()),(rows(),C.budgets(plain=10)),(rows(),C.budgets(compressed=10)),(rows(),C.budgets(line=10))]:
            with self.subTest(budget=budget),tempfile.TemporaryDirectory()as d:
                p=Path(d)/'evidence.xz.partial'
                with self.assertRaises(ValueError):C.stream_export(io.BytesIO(b''.join(json.dumps(x).encode()+b'\n'for x in data)),p,T,1,3,budget,'xz')
                self.assertTrue(p.exists())
        data=rows();data[1]['PayloadSha256']='0'*64
        with tempfile.TemporaryDirectory()as d,self.assertRaises(ValueError):C.stream_export(io.BytesIO(b''.join(json.dumps(x).encode()+b'\n'for x in data)),Path(d)/'tampered.xz',T,1,3,C.budgets(),'xz')
    def test_xz_decoder_memory_limit_and_bounded_output_chunks(self):
        raw=b'bounded output '*400000;packed=C.lzma.compress(raw,filters=[{'id':C.lzma.FILTER_LZMA2,'preset':1,'dict_size':C.XZ_DICTIONARY_BYTES}]);sha=hashlib.sha256(raw).hexdigest()
        actual=C.lzma.LZMADecompressor;calls=[]
        class Decoder:
            def __init__(self,*args,**kwargs):self.inner=actual(*args,**kwargs);self.options=kwargs
            def __getattr__(self,key):return getattr(self.inner,key)
            def decompress(self,data,**kwargs):
                calls.append(kwargs['max_length']);output=self.inner.decompress(data,**kwargs);assert len(output)<=C.CHUNK_BYTES;return output
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'large-expansion.xz';p.write_bytes(packed)
            with self.assertRaises(C.lzma.LZMAError):C.verify_compressed(p,'xz',C.budgets(),len(raw),sha,decoder_memory=1024**2)
            with self.assertRaises(ValueError):C.verify_compressed(p,'xz',C.budgets(),len(raw),sha,decoder_memory=65*1024**2)
            with patch.object(C.lzma,'LZMADecompressor',Decoder):result=C.verify_compressed(p,'xz',C.budgets(),len(raw),sha)
            self.assertEqual(len(raw),result['VerifiedPlainBytes']);self.assertGreater(len(calls),1);self.assertTrue(all(n==1024**2 for n in calls))
    def test_xz_mock_process_path_extension_and_proof_metadata(self):
        class Input(io.BytesIO):
            def close(self):self.saved=self.getvalue();super().close()
        class Process:
            def __init__(self,raw):self.stdin=Input();self.stdout=io.BytesIO(raw)
            def poll(self):return 0
            def wait(self,timeout):return 0
            def kill(self):raise AssertionError('Joined mock process must not be killed')
        process=Process(self.raw())
        financial={'Baseline':{'Ledger':{'Book':{'BookId':1}},'Fund':{'FundId':2},'Portfolio':{'PortfolioId':3}}}
        with tempfile.TemporaryDirectory()as d,patch.object(C,'owned_context',return_value=(T,{'Secrets':{'pg':'private-only-env'}})),patch.object(C.C,'read',return_value=json.dumps(financial).encode()),patch.object(C.subprocess,'Popen',return_value=process):
            result=C.capture_pg({},Path(d),{}, {'results':{'requiredprojections':{'sourcefence':3,'sourcesinspected':1}}},Path(d),None,C.budgets(),30,10,'xz')
            self.assertEqual('xz',result['Compression']['Format']);self.assertTrue(Path(result['Path']).name.endswith('.jsonl.xz'));self.assertTrue(Path(result['Path']).is_file());self.assertFalse((Path(d)/'owned-pg-original.jsonl.xz.partial').exists());self.assertFalse((Path(d)/'owned-pg-original.jsonl.gz').exists())
    def test_unknown_codec_rejected_before_output_creation(self):
        with tempfile.TemporaryDirectory()as d:
            p=Path(d)/'unsupported'
            with self.assertRaises(ValueError):C.stream_export(io.BytesIO(self.raw()),p,T,1,3,C.budgets(),'foreign')
            self.assertFalse(p.exists())
class RepositoryDeliveryTests(unittest.TestCase):
    def test_resource_dependency_is_resolved_from_repository(self):
        expected=SCRIPT_DIRECTORY/'Manage-BacktestingRunResources.py'
        self.assertEqual(SCRIPT_DIRECTORY.parents[1],C.C.WORKSPACE)
        with patch.object(C.C.importlib.util,'spec_from_file_location',side_effect=RuntimeError('test-only import boundary'))as boundary:
            with self.assertRaisesRegex(RuntimeError,'test-only import boundary'):C.C.load_resources()
        self.assertEqual(expected,boundary.call_args.args[1])

    def test_success_validator_rejects_failed_or_stopped_before_resource_loading(self):
        for status in ['Failed','Stopped']:
            with self.subTest(status=status),tempfile.TemporaryDirectory()as d,patch.object(C.C,'load_resources')as resources:
                p=Path(d)/'report.json';p.write_text(json.dumps({'accepted':{},'result':status,'workerJoined':True}))
                with self.assertRaisesRegex(ValueError,'successful standard driver'):C.C.validate(p,str(__import__('uuid').uuid4()))
                resources.assert_not_called()

if __name__=='__main__':unittest.main(verbosity=2)
