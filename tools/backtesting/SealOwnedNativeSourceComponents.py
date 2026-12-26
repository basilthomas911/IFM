"""Append-only compilation/component closure; no native, strategy, DB or host invocation."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,struct,xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'.artifacts/sp16'/('owned-native-composition-v1-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def native(p):return '\\\\?\\'+os.path.abspath(p)
def raw(p):return Path(native(p)).read_bytes()
def pin(p):
 b=raw(p);return {'Path':os.path.abspath(p),'Bytes':len(b),'Sha256':hashlib.sha256(b).hexdigest()}
def copy(p,to,expected=None):
 before=pin(p)
 if expected is not None and(before['Sha256']!=expected['Sha256']or before['Bytes']!=expected['Bytes']):raise ValueError('declared original pin mismatch '+str(p))
 q=OUT/to;Path(native(q.parent)).mkdir(parents=True,exist_ok=True);Path(native(q)).write_bytes(raw(p));after=pin(q)
 if(before['Bytes'],before['Sha256'])!=(after['Bytes'],after['Sha256']):raise ValueError('copy changed')
 return {'Source':before,'Frozen':after}
def suite(relative,count):
 p=ROOT/relative;c=ET.fromstring(raw(p)).find('.//{*}Counters')
 if c is None or int(c.attrib['passed'])!=count or int(c.attrib['total'])!=count or int(c.attrib['failed'])!=0:raise ValueError('test count')
 return {'Passed':count,'Evidence':copy(p,Path('evidence')/p.name)}
def imports(p):
 b=raw(p);pe=struct.unpack_from('<I',b,60)[0]
 if b[pe:pe+4]!=b'PE\0\0':raise ValueError('PE signature')
 sections,optional=struct.unpack_from('<H',b,pe+6)[0],pe+24;size=struct.unpack_from('<H',b,pe+20)[0]
 if struct.unpack_from('<H',b,optional)[0]!=0x20b:raise ValueError('x64 optional header')
 def offset(rva):
  for i in range(sections):
   at=optional+size+40*i;vs,va,rs,rp=struct.unpack_from('<IIII',b,at+8)
   if va<=rva<va+max(vs,rs):return rp+rva-va
  raise ValueError('unmapped RVA')
 rva=struct.unpack_from('<I',b,optional+112+8)[0];at=offset(rva);out=[]
 for i in range(128):
  d=struct.unpack_from('<IIIII',b,at+20*i)
  if not any(d):return out
  start=offset(d[3]);end=b.index(b'\0',start);out.append(b[start:end].decode('ascii'))
 raise ValueError('import bound')
sources=[Path(__file__),ROOT/'TomasAI.IFM.Shared.Contracts/Compatibility/TomasAI.IFM.Domain.MarketData.Shared/OptionFeedCapacity.cs']
for folder in ['SnapshotNativeFeedOwner','SnapshotNativeFeedOwner.UnitTests','SnapshotNativeFeedDriver','SnapshotNativeFeedDriver.UnitTests']:
 sources.extend(p for p in (ROOT/'tools/backtesting'/folder).rglob('*')if p.is_file()and not{'bin','obj'}&set(p.parts))
for rel in ['TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/NativeControl/BacktestingFileReplayProcess.cs','TomasAI.IFM.Application.Backtesting.AccessReferenceOverlay/NativeControl/GlobalFileEffectAliases.cs','TomasAI.IFM.Application.Backtesting.Control/BacktestingChildProcessJob.cs','TomasAI.IFM.Application.Backtesting.Control/BacktestingChildEnvironment.cs','TomasAI.IFM.Application.Backtesting.Control/BacktestingControlEvidence.cs']:sources.append(ROOT/rel)
crate=ROOT/'TomasAI.IFM.Application.MarketData.Rust'
sources.extend(p for p in crate.rglob('*')if p.is_file()and'target'not in p.relative_to(crate).parts and p.suffix in ['.rs','.toml','.lock','.json'])
OUT.mkdir(parents=True,exist_ok=False)
exe=ROOT/'.artifacts/sp16/native-replay-build-v1/target/debug/ifm-backtesting-market-data-sessions.exe'
result={'Schema':'IFM.SP16.OwnedNativeSourceComponentClosure.v1','AcceptedComponentOnly':True,'RootAdmitted':False,
 'FullFeedIntegrationQualified':False,'NativeProcessStarted':False,'DatabaseOpened':False,'StrategyInvocations':0,'FinancialLifecycleExecuted':False,
 'NativeBuild':{'Command':'cargo build --offline --locked --manifest-path TomasAI.IFM.Application.MarketData.Rust/replay-host/Cargo.toml --target-dir .artifacts/sp16/native-replay-build-v1/target -j 2','ExitCode':0,'RustCompiler':'rustc1.100.1 20ddd01716a87c0fcf06ae4752d85a4abc15bcdf x86_64-pc-windows-msvc LLVM23.1.5','ExistingWarnings':4,'Executable':copy(exe,Path('native')/exe.name),'Imports':imports(exe),'Pdb':copy(exe.parent/'ifm_backtesting_market_data_sessions.pdb',Path('native')/'ifm_backtesting_market_data_sessions.pdb'),'DependencyList':copy(exe.with_suffix('.d'),Path('native')/'build-dependencies.d'),'BuildLog':copy(ROOT/'.artifacts/sp16/native-replay-build-v1/rebuild-log.txt',Path('evidence')/'native-build-log.txt')},
 'Sources':[copy(p,Path('sources')/p.relative_to(ROOT))for p in sorted(set(sources))],
 'Suites':[suite('.artifacts/sp16/owned-native-owner-components-v1/test-results/owned-native-composition24.trx',24),suite('.artifacts/sp16/owned-native-owner-components-v1/test-results/native-causal-borrowed-owner-view.trx',20)],'Closures':[]}
for name,relative in [('owner','tools/backtesting/SnapshotNativeFeedOwner.UnitTests/bin/Debug/net11.0'),('causal-driver','tools/backtesting/SnapshotNativeFeedDriver.UnitTests/bin/Debug/net11.0')]:
 directory=ROOT/relative;result['Closures'].append({'Name':name,'Files':[copy(p,Path('closure')/name/p.relative_to(directory))for p in sorted(directory.rglob('*'))if p.is_file()]})
original_spec=Path('E:/IFM/Backtesting/RetiredDependencies/ifm-dr1-blockers-20261224T180204Z/ifm/.artifacts/blocker-resolution/prepared-data/morning-bull-daily-futures-v2-case-v13/source.json')
spec=json.loads(raw(original_spec));prepared=spec['Definitions'];original=spec['OriginalDefinitions']
result['SourceRecipeMaterials']={'OriginalSpecification':copy(original_spec,Path('inputs')/'original-source-specification.json'),
 'OriginalDefinitions':copy(Path(original['Path']),Path('inputs')/'es-definitions.zst',original),
 'PreparedDefinitions':copy(Path(prepared['PreparedPath']),Path('inputs')/'es-definitions.prepared.jsonl',{'Bytes':prepared['PreparedLength'],'Sha256':prepared['PreparedSha256']}),
 'Archive':copy(ROOT/'.artifacts/sp12/causal-native-inputs-v3/source.dbn',Path('inputs')/'source.dbn',spec['MarketArchives'][0]),
 'Classification':'SyntheticControlled original source; not live-market or independent economic oracle evidence',
 'Contract':spec['Contract'],'ProviderSymbol':spec['ProviderSymbol'],'Instrument':spec['Instrument'],'Publisher':spec['Publisher'],'Dataset':'GLBX.MDP3','ValueDate':spec['ValueDate'],
 'DeclaredInitialUtc':spec['InitialHistoryStartUtc'],'DeclaredBusinessStartUtc':spec['BusinessStartUtc'],'DeclaredEndExclusiveUtc':spec['BusinessExclusiveEndUtc'],
 'RootRequestAndSourcePolicyBinding':'Pending; original attempt IDs/native epoch/resources/published quote-age policy and exact request admission are not fabricated.'}
result['Scope']='24 pre-effect/immutable-file/real normal API controlled-publication checks +20 preserved causal driver checks. Rust executable compile/pins only: actual PID/handshake/archive/ApplyACK, W04 resources, genuine indicators/preparation/completions, native-to-journal and independent source/audit/nonfinancial acceptance remain unexecuted and unqualified.'
result['PriorPreservedComponentManifest']=pin(ROOT/'.artifacts/sp16/native-source-health-components-v1-20261220T010714988579Z/manifest.json')
manifest=OUT/'manifest.json';manifest.write_text(json.dumps(result,indent=2),encoding='utf-8');print(json.dumps(pin(manifest)))
