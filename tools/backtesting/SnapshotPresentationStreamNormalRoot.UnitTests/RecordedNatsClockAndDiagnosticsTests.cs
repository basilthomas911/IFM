using Ifm.SnapshotPresentationStreamNormalRoot;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.Application;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.EventModelActor;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.NatsJetStream.Contracts;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.Workloads;
namespace SnapshotPresentationStreamNormalRoot.UnitTests;
public class RecordedNatsClockAndDiagnosticsTests
{
 static AttemptSupervisor Owner(Guid run)
 {
  var p=new SupervisionProfile(new('a',64),"component",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
  var t=TimeProvider.System;var owner=new AttemptSupervisor(p,AttemptBudgetIdentity.Create(Guid.NewGuid(),new('b',64),t.GetUtcNow(),p,t),_=>{},t);owner.BindRun(run,1);return owner;
 }
 static NormalAuditNatsOptions PhysicalOptions(NatsConnectionManager connections,AttemptSupervisor owner)=>new("nats://127.0.0.1:14222",connections,owner.PhysicalTime,new(1,8,8,8,4,2),owner.Profile);
 [Theory][InlineData(false)][InlineData(true)]public async Task ActualFrameworkConstructorRejectsOldPhysicalOptionsButAcceptsSameRecordedClock(bool producer)
 {
  var run=Guid.NewGuid();using var owner=Owner(run);await using var connections=new NatsConnectionManager();
  var clock=PresentationStreamQueryRoot.CreateRecordedRunClock(1793802780000000001,run,1);var old=PhysicalOptions(connections,owner);
  if(producer)Assert.Throws<InvalidOperationException>(()=>new NatsActorProducer(old,NullLogger.Instance,connections,clock));
  else Assert.Throws<InvalidOperationException>(()=>new NatsActorConsumer(old,NullLogger.Instance,connections,timeProvider:clock));
  var selected=new PresentationRecordedNatsOptions(old,clock,owner);
  Assert.Same(clock,selected.BusinessClock);Assert.Same(owner.PhysicalTime,selected.PhysicalClock);Assert.Same(connections,selected.ConnectionManager);Assert.Equal(old.DispatcherCapacity,selected.DispatcherCapacity);
  if(producer){await using var actual=new NatsActorProducer(selected,NullLogger.Instance,connections,clock);}
  else{await using var actual=new NatsActorConsumer(selected,NullLogger.Instance,connections,timeProvider:clock);}
 }
 [Fact]public async Task ActualNormalProducerAndConsumerResolveInBothContainersOnTheSameReplayClockWithoutNetwork()
 {
  var run=Guid.NewGuid();using var owner=Owner(run);await using var connections=new NatsConnectionManager();
  var clock=PresentationStreamQueryRoot.CreateRecordedRunClock(1793802780000000001,run,1);var diagnostics=new PresentationRootDiagnostics(NullLogger.Instance);
  var path=Path.Combine(Path.GetTempPath(),"ifm-presentation-di-"+run.ToString("N"));Directory.CreateDirectory(path);var config=new ConfigurationManager();config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;config["AppSettings:Fmp:Enabled"]="false";config["Backtesting:MutableDirectory"]=path;
  foreach(var p in BacktestingRunStoragePaths.Create(path))config[p.Key]=p.Value;
  var env=new Env{ContentRootPath=path};var services=new ServiceCollection();using var container=new Container();services.AddSimpleInjector(container,o=>o.DisposeContainerWithServiceProvider=false);
  services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddSingleton<IHostEnvironment>(env);services.AddSingleton<TimeProvider>(clock);services.AddLogging(b=>b.AddProvider(diagnostics));services.AddSingleton<ILogger>(diagnostics);container.RegisterInstance<ILogger>(diagnostics);
  CoreServiceRegistration.RegisterServices(services,config,diagnostics,env,clock);services.AddSingleton(connections);services.AddSingleton(PhysicalOptions(connections,owner));PresentationRecordedNatsOptions.Install(services,clock,owner);PresentationStreamQueryRestrictions.Close(services,container);
  await using var provider=services.BuildServiceProvider(new ServiceProviderOptions{ValidateScopes=true,ValidateOnBuild=false});provider.UseSimpleInjector(container);var resolver=provider.GetRequiredService<IContainerInstance>();
  var consumer=provider.GetRequiredService<IActorConsumer>();var producer=provider.GetRequiredService<IActorProducer>();
  Assert.IsType<NatsActorConsumer>(consumer);Assert.IsType<NatsActorProducer>(producer);Assert.IsType<NatsActorConsumer>(resolver.Resolve<IActorConsumer>());Assert.IsType<NatsActorProducer>(resolver.Resolve<IActorProducer>());
  Assert.Same(clock,provider.GetRequiredService<TimeProvider>());Assert.Same(clock,provider.GetRequiredService<PresentationRecordedNatsOptions>().BusinessClock);
  Assert.Empty(provider.GetServices<IHostedService>());
 }
 [Fact]public async Task ForeignRecordedRunCannotReplaceTheOriginalPhysicalOwner()
 {
  using var owner=Owner(Guid.NewGuid());await using var connections=new NatsConnectionManager();
  var clock=PresentationStreamQueryRoot.CreateRecordedRunClock(1793802780000000001,Guid.NewGuid(),1);
  Assert.Throws<InvalidDataException>(()=>new PresentationRecordedNatsOptions(PhysicalOptions(connections,owner),clock,owner));
 }
 [Fact]public async Task OriginalStartupFaultIsRetainedBeforeSupervisionCanMaskItWithAdmissionCancellation()
 {
  using var owner=Owner(Guid.NewGuid());var diagnostics=new PresentationRootDiagnostics(NullLogger.Instance);
  await Assert.ThrowsAnyAsync<Exception>(()=>owner.RunIoAsync<bool>(_=>
  {
   try{throw new InvalidOperationException("Controlled original child startup dependency fault");}
   catch(Exception actual){diagnostics.RecordActualFailure("ActualActorRuntimeStartup",actual);throw;}
  },default));
  await owner.JoinAsync();var actual=diagnostics.Capture();Assert.NotNull(actual.FirstFault);Assert.Contains("original child startup dependency",actual.FirstFault.ExceptionMessage);Assert.Equal(1,actual.Seen);
 }
 [Fact]public async Task ActualActorRuntimeLogsPerChildFailureAndNeverMarksReadinessOnFailedStartup()
 {
  var diagnostics=new PresentationRootDiagnostics(NullLogger.Instance);var supervisor=Substitute.For<IActorSupervisor>();var container=Substitute.For<IContainerInstance>();var registry=Substitute.For<IActorRegistry>();var factory=Substitute.For<IActorFactory>();var actor=Substitute.For<IActor>();
  var mailbox=new ActorMailboxId(ActorType.Query,"ControlledPresentationQuery");actor.Id.Returns(mailbox);registry.ActorTypes.Returns([typeof(IActor)]);factory.GetActor(typeof(IActor)).Returns(actor);supervisor.Container.Returns(container);container.Resolve<IActorRegistry>().Returns(registry);container.Resolve<IActorFactory>().Returns(factory);
  supervisor.StartAsync(mailbox,Arg.Any<CancellationToken>()).Returns(_=>ValueTask.FromException(new InvalidOperationException("Controlled actual child start failure")));
  await Assert.ThrowsAsync<InvalidOperationException>(()=>ActorRuntimeStartup.StartAsync(supervisor,diagnostics,new ActorRuntimeStartupOptions{MaximumConcurrency=1},default).AsTask());
  Assert.Contains(diagnostics.Capture().Records,r=>r.Message.Contains("Starting",StringComparison.Ordinal));Assert.Contains("actual child start failure",diagnostics.Capture().FirstFault!.ExceptionMessage);
  supervisor.DidNotReceive().SetReadiness(true);await supervisor.Received(1).ShutdownAsync(Arg.Any<CancellationToken>());
 }
 [Fact]public void LogsRemainFiniteAndPreserveTheFirstOriginalFaultAfterOverflow()
 {
  var diagnostics=new PresentationRootDiagnostics(NullLogger.Instance);
  for(var i=0;i<200;i++)diagnostics.LogInformation("Starting child {Child} {Payload}",i,new string('x',4096));
  diagnostics.RecordActualFailure("ActualActorRuntimeStartup",new InvalidOperationException("password=controlled-secret token=controlled-token"));
  var actual=diagnostics.Capture();Assert.True(actual.Dropped>0);Assert.True(actual.RetainedBytes<=PresentationRootDiagnostics.MaximumBytes);Assert.True(actual.Records.Length<=PresentationRootDiagnostics.MaximumRecords);Assert.NotNull(actual.FirstFault);
  var json=System.Text.Json.JsonSerializer.Serialize(actual);Assert.DoesNotContain("controlled-secret",json);Assert.DoesNotContain("controlled-token",json);
 }
 sealed class Env:IHostEnvironment{public string EnvironmentName{get;set;}="Backtesting";public string ApplicationName{get;set;}="PresentationReplayConsumerDI";public string ContentRootPath{get;set;}="";public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
}
