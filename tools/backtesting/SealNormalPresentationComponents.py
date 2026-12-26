from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os
ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'.artifacts/sp17'/('normal-query-native-components-v2-'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
def native(p):return '\\\\?\\'+str(Path(p).resolve())
def raw(p):return Path(native(p)).read_bytes()
def pin(p):return {'Path':str(Path(p).resolve()),'Bytes':len(raw(p)),'Sha256':hashlib.sha256(raw(p)).hexdigest()}
def copy(p,d):
 os.makedirs(native(d.parent),exist_ok=True);Path(native(d)).write_bytes(raw(p));assert raw(p)==raw(d);return pin(d)
sources=[]
for base in ['TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots/Presentation','TomasAI.IFM.Application.Storage/EsDailySnapshot/Presentation','TomasAI.IFM.Domain.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots/Query','TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests']:
 sources.extend(p for p in (ROOT/base).glob('*') if p.is_file() and p.suffix in ['.cs','.csproj','.md'])
for name in ['TomasAI.IFM.Application.Storage/EsDailySnapshot/EsDailySnapshotSchema.cs','TomasAI.IFM.Application.Storage/EsDailySnapshot/EsDailySnapshotProjection.cs','TomasAI.IFM.Application.Api.Server.Core/DependencyInjection/Trading/RegisterEsDailySnapshotPresentation.cs','TomasAI.IFM.Application.Api.Server.Core/DependencyInjection/Trading/RegisterWorkflowServices.cs','TomasAI.IFM.UI.Rust.eGui/src/lib.rs','TomasAI.IFM.UI.Rust.eGui/src/models/mod.rs','TomasAI.IFM.UI.Rust.eGui/src/models/es_daily_snapshot.rs','TomasAI.IFM.UI.Rust.eGui/src/services/mod.rs','TomasAI.IFM.UI.Rust.eGui/src/services/es_daily_snapshot.rs','TomasAI.IFM.UI.Rust.eGui/src/state/strategy.rs','TomasAI.IFM.UI.Rust.eGui/src/state/strategy/es_daily.rs','TomasAI.IFM.UI.Rust.eGui/src/strategy/strategy_workspace.rs','TomasAI.IFM.UI.Rust.eGui/src/app/runtime.rs','TomasAI.IFM.UI.Rust.eGui/tests/es_daily_snapshot_presentation.rs','TomasAI.IFM.UI.Rust.eGui/tests/fixtures/backend/contracts.json','TomasAI.IFM.UI.Rust.eGui/Cargo.toml','TomasAI.IFM.UI.Rust.eGui/Cargo.lock']:
 sources.append(ROOT/name)
sources.extend((ROOT/'TomasAI.IFM.UI.Rust.eGui/tests/fixtures/backend').glob('snapshot-*'));sources.append(Path(__file__))
os.makedirs(native(OUT));frozen=[]
for p in sources:frozen.append(copy(p,OUT/'source'/p.relative_to(ROOT)))
closure=ROOT/'TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests/bin/Debug/net11.0'
for p in closure.rglob('*'):
 if p.is_file():frozen.append(copy(p,OUT/'csharp-tests'/p.relative_to(closure)))
rust=ROOT/'.artifacts/sp17/normal-rust-v2-target/debug'
for pattern in ['es_daily_snapshot_presentation-*.exe','ifm_ui_egui-3ea692be5b9d3341.exe','market_outlook-*.exe','outlook-*.exe','strategy_workspace-*.exe','status_console_replay-*.exe']:
 found=list((rust/'deps').glob(pattern));assert len(found)==1,(pattern,len(found));frozen.append(copy(found[0],OUT/'rust-tests'/found[0].name))
frozen.append(copy(rust/'ifm-ui-egui.exe',OUT/'native/ifm-ui-egui.exe'))
for p in (ROOT/'.artifacts/sp17/normal-presentation-v2').rglob('*'):
 if p.is_file():frozen.append(copy(p,OUT/'evidence'/p.relative_to(ROOT/'.artifacts/sp17/normal-presentation-v2')))
manifest={'Schema':'IFM.SP17.NormalQueryNativeComponentClosure.v2','Status':'ComponentOnly_NotSqlNatsOrNativeWindowAcceptance','CsharpPassed':24,'NormalRustContractAndRendererPassed':13,'PreservedWorkspaceAndOutlookPassed':14,'ActualTypedStatePassed':1,'NatsConsoleIntegrationSkipped':1,'DatabaseOperations':0,'StrategyEvaluations':0,'FinancialSubmissions':0,'DevelopmentStarted':False,'NativeWindowOpened':False,'SealedV11V12Changed':False,'SourcePins':[pin(p)for p in sources],'FrozenFiles':frozen,'ActualConsumedOwnerPins':[pin(closure/n)for n in ['TomasAI.IFM.Application.Contracts.Trade.dll','TomasAI.IFM.Application.Storage.dll','TomasAI.IFM.Domain.Trade.dll','TomasAI.IFM.Application.Api.Server.Core.dll','TomasAI.IFM.Application.Backtesting.SnapshotPresentation.UnitTests.dll']],'RemainingGates':'Preserved README: actual owned PostgreSQL query/migration, NATS actor transport, audit invalidation/refresh, native UI observations and console endpoint; no acceptance inferred from headless tests.'}
Path(native(OUT/'manifest.json')).write_text(json.dumps(manifest,indent=2),encoding='utf-8');print(json.dumps({'Manifest':pin(OUT/'manifest.json'),'Sources':len(sources),'FrozenFiles':len(frozen)}))
