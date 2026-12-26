using System.Collections.Immutable;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class FinancialProtectionNativeRecipeTests
{
 static (FinancialOwnedInvocationEnvelope Envelope,SnapshotRuntimeProfileBinding Profile,FinancialProtectionNativeRecipe Recipe) Metadata()
 {
  var(e,_)=FinancialCommandIdentityTests.Data();var session=new EsDailySessionEntityId(e.Subject.RunId,new(2026,11,4),e.Subject.Contract,"Controlled_Metadata_NotNativeObservation");e=e with{Subject=e.Subject with{SourceSessionId=session.CommandStream}};
  var pin=e.Worker.Package;var p=new SnapshotRuntimeProfileBinding(new(1,"ApplicationLifecycle.Runtime.v1",EsDailyProfile.ApplicationLifecycle,pin,new('a',64),new("ApplicationLifecycle.Resources.v1",true,true,false,"OwnedEmulatorOnly",[]),null!,null!,ImmutableDictionary<string,string>.Empty),null!,new("Controlled_NotQualified",false,true),new('a',64));
  var native=pin with{Path="C:/component-source-native-not-started.exe"};
  var r=new FinancialProtectionNativeRecipe(1,"FinancialProtectionNativeResources.v1",e.Subject,true,false,session,e.Subject.ClockGeneration,Guid.NewGuid(),1407,1000,1710,1706,1,pin,native,pin,pin,pin,pin,e.ClockAndCausalTape,e.Worker.OriginalBudget,p.Manifest.Resources,pin,pin,pin);
  return(e,p,r);
 }
 [Fact]public void Protection_native_requirement_does_not_claim_full_feed_startup_or_financial_readiness()
 {
  var(e,p,r)=Metadata();FinancialProtectionNativeResources.ValidateIdentity(r,e,p);Assert.True(r.ProtectionNativeRequired);Assert.False(r.FullFeedIntegrationRequired);Assert.False(p.Manifest.Recipe.RequiresNativeMarketData);Assert.False(e.RootAdmitted);
 }
 [Theory][InlineData("native")][InlineData("feed")][InlineData("clock")][InlineData("trade")][InlineData("session")][InlineData("raw")][InlineData("signal")][InlineData("budget")][InlineData("profile")][InlineData("tape")]
 public void Missing_or_foreign_protection_resource_bindings_reject_before_any_file_or_process_is_opened(string field)
 {
  var(e,p,r)=Metadata();var other=new WorkerPinnedFile("C:/not-opened",2,new('b',64));
  r=field switch{"native"=>r with{ProtectionNativeRequired=false},"feed"=>r with{FullFeedIntegrationRequired=true},"clock"=>r with{WorkerGeneration=Guid.NewGuid()},"trade"=>r with{NativeTradeEpoch=Guid.Empty},"session"=>r with{SourceSession=r.SourceSession with{ScopeId=Guid.NewGuid()}},"raw"=>r with{RequiredPrefixRawOrdinal=0},"signal"=>r with{RequiredSignalEventNs=0},"budget"=>r with{OriginalBudget=other},"profile"=>r with{ResourceProfile=other},"tape"=>r with{ClockAndCausalTape=other},_=>throw new Exception()};
  Assert.Throws<InvalidDataException>(()=>FinancialProtectionNativeResources.ValidateIdentity(r,e,p));
 }
 [Theory][InlineData("producer")][InlineData("image")][InlineData("hash")]
 public void Native_trade_epoch_and_exact_image_cannot_be_replaced_by_worker_generation_or_another_process(string field)
 {
  var(e,_,r)=Metadata();var pin=e.Worker.Package;var prepared=new FinancialPreparedOwners(e.Subject,new(1,1,r.NativeExecutable.Path,r.NativeExecutable.Sha256),r.NativeTradeEpoch,pin,pin,pin,pin);
  FinancialProtectionNativeResources.ValidatePreparedIdentity(r,prepared);prepared=field switch{"producer"=>prepared with{ActualProducerEpoch=r.WorkerGeneration},"image"=>prepared with{NativeProcess=prepared.NativeProcess with{ExecutablePath="C:/other-not-started.exe"}},"hash"=>prepared with{NativeProcess=prepared.NativeProcess with{ExecutableSha256=new('b',64)}},_=>throw new Exception()};
  Assert.Throws<InvalidDataException>(()=>FinancialProtectionNativeResources.ValidatePreparedIdentity(r,prepared));
 }
}
