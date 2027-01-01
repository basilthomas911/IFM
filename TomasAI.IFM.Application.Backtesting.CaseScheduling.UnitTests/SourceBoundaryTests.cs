using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseScheduling;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
public partial class OrderingTests
{
 [Fact]public async Task Verified_archive_range_allows_quiet_timer_progress_but_decoder_failure_is_not_EOF()
 {
  var directory=Path.Combine(Path.GetTempPath(),"w05-quiet-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);var path=Path.Combine(directory,"codec-fixture");await File.WriteAllBytesAsync(path,new byte[8]);
  try{foreach(var fail in new[]{false,true}){var f=new Fixture();var hash=Convert.ToHexStringLower(SHA256.HashData(new byte[8]));var source=new ReplayMbp10ArchiveSource(new QuietDecoder(fail),"GLBX.MDP3",1,1,[new("x",1,path,8,hash,Start,Start.AddTicks(3))]);int calls=0;using var timer=f.Scheduler.Schedule("ordinary",TimeSpan.FromTicks(1),Timeout.InfiniteTimeSpan,_=>{calls++;return ValueTask.CompletedTask;});var driver=new ReplayCoordinator<ReplayMarketFrame>(f.Generation,f.Clock,f.Barrier,new QuietDispatch(f),TimeSpan.FromSeconds(2),f.Registry);var operation=driver.RunAsync(source.ReadRange(Start,Start.AddTicks(3),TimeSpan.FromSeconds(1)),Start.AddTicks(3),default);if(fail){await Assert.ThrowsAsync<IOException>(()=>operation);Assert.Equal(Start,f.Clock.GetUtcNow());Assert.Equal("Failure",f.Ordering.FinalBoundary!.Cut.Reason);Assert.Equal(0,calls);}else{await operation;Assert.Equal(Start.AddTicks(1),f.Clock.GetUtcNow());Assert.Equal(1,calls);Assert.Single(f.Ordering.VerifiedCoverage());Assert.Equal("EOF",f.Ordering.FinalBoundary!.Cut.Reason);}Assert.Empty(f.Ordering.ClockReceipts());}}
  finally{File.Delete(path);Directory.Delete(directory);}
 }
 sealed class QuietDecoder(bool fail):IReplayMarketArchiveDecoder
 {public async IAsyncEnumerable<ReplayMarketFrame> ReadReplayMbp10Async(Stream input,string path,long length,string sha,string dataset,uint source,TimeSpan budget,[EnumeratorCancellation]CancellationToken token=default){await Task.CompletedTask;if(fail)throw new IOException("explicit component decoder failure");yield break;}}
 sealed class QuietDispatch(Fixture f):IReplayFrameDispatcher<ReplayMarketFrame>
 {public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration g,DateTimeOffset at,CancellationToken t)=>ValueTask.CompletedTask;public ValueTask DispatchInputAsync(ReplayScheduledInput<ReplayMarketFrame> i,ReplayCausalBarrier.Work w,CancellationToken t)=>throw new Exception("quiet source has no frames");public async ValueTask DispatchDueTimersAsync(ReplayTimeProvider c,ReplayCausalBarrier.Work w,CancellationToken t){using var scope=f.Registry.EnterRoot(w);await f.Scheduler.DispatchDueAsync(w,t);}}
 [Fact]public void Deferred_declarations_and_pending_snapshots_cannot_be_mutated_to_satisfy_future_input()
 {var ledger=new ReplaySchedulingLedger(new(Guid.NewGuid(),1,Guid.NewGuid(),"run"));var frame=Guid.NewGuid();ledger.Begin(K("x",ReplayRootPhase.Market),frame);var deps=new[]{"input:future#1"};ledger.Register(new("a",N,deps,true,"original"),frame);deps[0]="input:x#1";ledger.Pending()[0].Requirement.Prerequisites[0]="input:x#1";ledger.InputApplied();Assert.Empty(ledger.Ready(N));Assert.Single(ledger.Pending());}
 [Fact]public void Provider_sequence_reset_needs_a_new_declared_source_epoch_identity()
 {var ledger=new ReplaySchedulingLedger(new(Guid.NewGuid(),1,Guid.NewGuid(),"run"));ledger.Begin(K("session1",ReplayRootPhase.Market,seq:5),Guid.NewGuid());ledger.CompleteRoot();Assert.Throws<InvalidOperationException>(()=>ledger.Begin(K("session1",ReplayRootPhase.Market,seq:1,ordinal:2,at:N+100),Guid.NewGuid()));ledger.Begin(K("session2",ReplayRootPhase.Market,seq:1,at:N+100),Guid.NewGuid());ledger.CompleteRoot();Assert.Equal("session2",ledger.LastRoot!.SourceId);}
 [Fact]public void Duplicate_properties_unknown_fields_and_foreign_profile_pins_fail_closed()
 {var bytes=JsonSerializer.SerializeToUtf8Bytes(Profile());Assert.Equal(ReplayRootKey.Contract,ReplayOrderingProfile.Read(bytes,H,H).OrderingContract);Assert.Throws<InvalidDataException>(()=>ReplayOrderingProfile.Read(bytes,new('b',64),H));var text=System.Text.Encoding.UTF8.GetString(bytes);Assert.Throws<InvalidDataException>(()=>ReplayOrderingProfile.Read(System.Text.Encoding.UTF8.GetBytes(text.Insert(1,"\"Version\":1,")),H,H));Assert.Throws<JsonException>(()=>ReplayOrderingProfile.Read(System.Text.Encoding.UTF8.GetBytes(text.Insert(1,"\"Complete\":true,")),H,H));}
 [Fact]public async Task Actual_coordinator_flushes_trading_projection_in_its_source_root_before_next_input()
 {var f=new Fixture();var dispatch=new ProjectionDispatch(f);var driver=new ReplayCoordinator<int>(f.Generation,f.Clock,f.Barrier,dispatch,TimeSpan.FromSeconds(2),f.Registry);await driver.RunAsync(Inputs(f.Input(1),f.Input(2)),Start.AddTicks(1),default);Assert.Equal(new[]{"input1","flush1","input2","flush2"},f.Seen);}
 sealed class ProjectionDispatch(Fixture f):IReplayFrameDispatcher<int>,IReplayProjectionBoundary
 {int pending;public bool HasPendingProjection=>pending!=0;public ValueTask AcknowledgeNativeClockAsync(ReplayGeneration g,DateTimeOffset at,CancellationToken t)=>ValueTask.CompletedTask;public ValueTask DispatchInputAsync(ReplayScheduledInput<int> i,ReplayCausalBarrier.Work w,CancellationToken t){f.Seen.Add("input"+i.Payload);pending=i.Payload;return ValueTask.CompletedTask;}public ValueTask DispatchDueTimersAsync(ReplayTimeProvider c,ReplayCausalBarrier.Work w,CancellationToken t)=>ValueTask.CompletedTask;public ValueTask FlushProjectionAsync(ReplayCausalBarrier.Work w,CancellationToken t){using var scope=f.Registry.EnterRoot(w);f.Seen.Add("flush"+pending);pending=0;return ValueTask.CompletedTask;}}
}
