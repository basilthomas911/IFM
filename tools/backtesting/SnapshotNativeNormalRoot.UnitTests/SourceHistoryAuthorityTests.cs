using Ifm.SnapshotNativeNormalRoot;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class SourceHistoryAuthorityTests
{
 [Fact]public async Task Missing_active_frame_rejects_before_any_manifest_or_prepared_cache_file_open()
 {
  using var f=new Fixture();var reader=new NativeSourceArchiveImportReader(f.Authority,f.Owner,f.Clock,new CmeFuturesMarketSessionCalendar());
  var error=await Assert.ThrowsAsync<InvalidDataException>(()=>reader.ReadAsync(f.Command,default));Assert.Equal("SOURCE_ROOT.HISTORY_EXACT_OWNED_IMPORT_PHASE",error.Message);Assert.Null(reader.Usage);
 }
 [Fact]public void Declared_cache_is_not_loaded_in_constructor_or_replaced_with_calculated_ready_state()
 {
  using var f=new Fixture();var authority=f.Authority with{PreparedHistory=new(f.Authority.Manifest.Path+".missing-cache",8,new('a',64))};var reader=new NativeSourceArchiveImportReader(authority,f.Owner,f.Clock,new CmeFuturesMarketSessionCalendar());Assert.Null(reader.Usage);
 }
 [Fact]public void Exact_import_actor_family_adds_only_the_normal_capture_only_session_and_history_owners()
 {
  var registry=new NativeOriginalHistoryActorRegistry();Assert.Equal(25,registry.ImplementationTypes.Length);Assert.Contains(registry.ImplementationTypes,t=>t.Name=="EsDailyStrategySessionCommandActor");Assert.Contains(registry.ImplementationTypes,t=>t.Name=="EsDailyStrategyHistoryCommandActor");Assert.DoesNotContain(registry.ImplementationTypes,t=>t.FullName!.Contains("Portfolio")||t.Name=="IntrinsicTimeStrategyWorkflowCommandActor");registry.RequireExact(registry);
 }
 sealed class Fixture:IDisposable
 {
  public readonly AttemptSupervisor Owner;public readonly ReplayTimeProvider Clock;public readonly NativeOriginalHistoryAuthority Authority;public readonly ImportEsDailyArchiveSessionCommand Command;
  public Fixture(){const long M=1048576;var hash=new string('a',64);var run=Guid.NewGuid();var p=new SupervisionProfile(hash,"Source.History.Component",240,60,60,120,60,120,40,15,64,4*M,4,4096*M,4,512*M,256*M,64*M,64*M,64,4*M,100,new(1,1,100,1000,1,1,100,100,100,100),100,100);Owner=new(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),hash,DateTimeOffset.UtcNow,p).BindRun(run,1),_=>{});Clock=new(new(2026,11,4,14,30,0,TimeSpan.Zero),new(run,1),64);Authority=new(new(Path.Combine(Path.GetTempPath(),"source-no-open-"+Guid.NewGuid().ToString("N")+".json"),8,hash),Guid.NewGuid(),new(2026,11,4),250,null);Command=new(){CommandId=Guid.NewGuid(),EntityId=new(Authority.ScopeId,new(2026,11,3),"ES20261218","RawWithInitialBarCalibration.v1"),ManifestSha256=hash,EntryKey="original"};}
  public void Dispose()=>Owner.Dispose();
 }
}
