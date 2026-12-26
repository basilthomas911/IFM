using System.Text.Json;
using Ifm.SnapshotFinancialNativeSession;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotNativeFeedOwner;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class NativeSessionGuardTests
{
 static (FinancialOwnedSubject Subject,FinancialProtectionNativeRecipe Policy,NativeFeedOwnedRequest Request,string Root,long Ns) Data()
 {
  var r=JsonSerializer.Deserialize<NativeFeedOwnedRequest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"source-request.json")))!;
  var root=Path.Combine(Path.GetTempPath(),"ifm-controlled-native-session-not-started");r=r with{MutableDirectory=Path.Combine(root,"native")};
  var session=new EsDailySessionEntityId(r.RunId,r.Source.ValueDate,r.Source.Contract,"ControlledNativeSessionGuardOnly");
  var s=new FinancialOwnedSubject(r.RunId,r.Generation,Guid.NewGuid(),Guid.NewGuid(),session.CommandStream,"1","1","paper",r.Source.Contract);
  var pin=new WorkerPinnedFile("C:/controlled-not-opened",1,new('a',64));
  var p=new FinancialProtectionNativeRecipe(1,"FinancialProtectionNativeResources.v1",s,true,false,session,s.ClockGeneration,r.NativeEpoch,1406,1000,1710,1706,1,
   pin,new(r.Executable.Path,r.Executable.Bytes,r.Executable.Sha256),pin,new(r.Archive.Path,r.Archive.Bytes,r.Archive.Sha256),pin,pin,pin,pin,pin,pin,pin,pin);
  return(s,p,r,root,checked((r.InitialUtc.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100));
 }
 [Fact]public void SourceMetadataSupportsDistinctWorkerAndNativeBookEpochWithoutClaimingFinancialReadiness()
 {var(s,p,r,root,ns)=Data();Assert.NotEqual(p.WorkerGeneration,p.NativeTradeEpoch);FinancialNativeSessionGuards.Require(s,p,r,ns,root);}
 [Theory][InlineData("run")][InlineData("generation")][InlineData("native")][InlineData("archive")][InlineData("executable")][InlineData("outside")][InlineData("definition")][InlineData("window")][InlineData("clock")][InlineData("prefix")]
 public void ForeignOrUnboundedSourceIsRejectedBeforeOpeningFilesOrLaunchingNative(string field)
 {
  var(s,p,r,root,ns)=Data();r=field switch{
   "run"=>r with{RunId=Guid.NewGuid()},"generation"=>r with{Generation=r.Generation+1},"native"=>r with{NativeEpoch=p.WorkerGeneration},
   "archive"=>r with{Archive=r.Archive with{Sha256=new('b',64)}},"executable"=>r with{Executable=r.Executable with{Sha256=new('b',64)}},
   "outside"=>r with{MutableDirectory=Path.Combine(Path.GetTempPath(),"other-not-started")},"definition"=>r with{PreparedDefinitions=r.PreparedDefinitions with{SourceSha256=new('b',64)}},
   "window"=>r with{EndExclusiveUtc=r.BusinessStartUtc},"prefix"=>r with{MaximumPrefixFrames=0},_=>r};if(field=="clock")ns-=1000;
  Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.Require(s,p,r,ns,root));
 }
 [Theory][InlineData("worker")][InlineData("journal")][InlineData("empty-native")][InlineData("session")][InlineData("prefix")][InlineData("bounds")][InlineData("feed")]
 public void ProtectionIdentityAndBookScopeCannotBeSubstituted(string field)
 {
  var(s,p,r,root,ns)=Data();p=field switch{"worker"=>p with{WorkerGeneration=Guid.NewGuid()},"journal"=>p with{Subject=s with{SourceJournalEpoch=Guid.NewGuid()}},"empty-native"=>p with{NativeTradeEpoch=Guid.Empty},"session"=>p with{SourceSession=p.SourceSession with{ScopeId=Guid.NewGuid()}},"prefix"=>p with{RequiredPrefixRawOrdinal=0},"bounds"=>p with{MaximumRawFrames=4097},_=>p with{FullFeedIntegrationRequired=true}};
  Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.Require(s,p,r,ns,root));
 }
 [Fact]public void EmptyNativeBookPolicyCannotGrantIndicatorOrFullFeedReadiness()
 {var(s,_,_,_,_)=Data();var p=new FinancialNativeBookInitialization(1,"FinancialNativeBookInitialization.v1",s,"ExplicitEmptyBookHistoryBeforeOriginalPrefix",false,false);FinancialNativeSessionGuards.RequireInitialization(p,s);Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.RequireInitialization(p with{IndicatorReadinessGranted=true},s));Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.RequireInitialization(p with{FullFeedIntegrationQualified=true},s));}
 [Fact]public void RequiredMarkerMustMatchExactOriginalTimestamp()
 {var(_,p,_,_,_)=Data();var raw=new ReplayMarketFrame{Ordinal=p.RequiredPrefixRawOrdinal,EventNs=p.RequiredSignalEventNs};var row=new ReplayScheduledInput<ReplayMarketFrame>(p.RequiredSignalEventNs+1000,p.RequiredSignalEventNs,p.RequiredSignalEventNs+1000,"ES.MBP10",checked((long)p.RequiredPrefixRawOrdinal),ReplayInputPriority.MarketData,raw);FinancialNativeSessionGuards.RequireOriginalMarker(p,[row]);Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.RequireOriginalMarker(p with{RequiredSignalEventNs=p.RequiredSignalEventNs+1},[row]));}
 [Fact]public void AbsentOrDuplicateRequiredMarkerCannotBecomePrepared()
 {var(_,p,_,_,_)=Data();Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.RequireOriginalMarker(p,[]));var raw=new ReplayMarketFrame{Ordinal=p.RequiredPrefixRawOrdinal,EventNs=p.RequiredSignalEventNs};var row=new ReplayScheduledInput<ReplayMarketFrame>(1000,p.RequiredSignalEventNs,1000,"ES.MBP10",checked((long)p.RequiredPrefixRawOrdinal),ReplayInputPriority.MarketData,raw);Assert.Throws<InvalidDataException>(()=>FinancialNativeSessionGuards.RequireOriginalMarker(p,[row,row]));}
}
