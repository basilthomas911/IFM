using Microsoft.Extensions.DependencyInjection;
using SimpleInjector;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using Ifm.InMemoryCSharp;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.EventLog;
using TomasAI.IFM.Shared.EventSourcing;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

var limits=new EsDailyJournalReadLimits(64,64,64,128,1048576,2097152,8388608,16777216,32,100000);
var passed=0;
void Check(bool condition){if(!condition)throw new Exception("Assertion failed");passed++;}
void Reject(Action action){try{action();}catch(InvalidDataException){passed++;return;}throw new Exception("Expected fail-closed rejection");}
var cache=new FinancialCommittedJournalCache("fresh",limits,1048576);
Check(ReferenceEquals(cache,cache.Create(limits)));
Reject(()=>cache.Create(limits with{MaximumFrames=63}));
Check(await cache.HeadAsync("fresh",default)==0);
Reject(()=>cache.ReadAsync("fresh",0,1,default).GetAwaiter().GetResult());
Reject(()=>cache.HeadAsync("other",default).GetAwaiter().GetResult());
// Only a real callback carries authority in the integrated host. This unit check supplies typed
// storage results directly to test retention mechanics, and does not claim DB durability.
var fact=new EsDailyFramesObservedEvent{EventId=17};
cache.ObserveCommitted("fresh",new DomainEventCollection([fact]),[new EsDailyCommittedEventAssignment(17,1)]);
Check(await cache.HeadAsync("fresh",default)==1);
var page=await cache.ReadAsync("fresh",0,1,default);
Check(page.Head==1&&page.Rows.Single().EventLogId==17&&page.Rows.Single().Revision==1&&page.Rows.Single().IsFrames);
var first=page.Rows.Single().Payload!;var before=first[0];first[0]^=255;
Check((await cache.ReadAsync("fresh",0,1,default)).Rows.Single().Payload![0]==before);
cache.ObserveCommitted("other",new(),[]);
Check(cache.CommittedRows==1);
cache.ObserveCommitted("fresh",new([fact]),[new EsDailyCommittedEventAssignment(17,1)]);
Check(cache.CommittedRows==1);
// A page reports the requested committed cut, matching SQL LEAST(currentversion, through).
cache.ObserveCommitted("fresh",new([fact with{EventId=18}]),[new EsDailyCommittedEventAssignment(18,2)]);
Check((await cache.ReadAsync("fresh",0,1,default)).Head==1&&await cache.HeadAsync("fresh",default)==2);
Reject(()=>cache.ObserveCommitted("fresh",new([fact]),[new EsDailyCommittedEventAssignment(17,4)]));
try{await cache.HeadAsync("fresh",default);throw new Exception("Faulted cache reopened");}catch(InvalidOperationException){passed++;}
// Exercise the compiled normal context completion method used by both SaveEvents overloads
// and the atomic command-event path. The fake append task controls commit completion; no SQL is run.
var context=(EventSourceActorDbContext)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(EventSourceActorDbContext));
var callbacks=0;
context.InstallCommittedEventObserver((stream,events,assignments)=>{Check(stream=="normal"&&events[0].EventId==23&&assignments[0].StreamVersion==1);callbacks++;});
var completion=typeof(EventSourceActorDbContext).GetMethod("CompleteObservedAppendAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
Task<DomainEventCollection> Append(Task<EventLogAppendResult> task)=> (Task<DomainEventCollection>)completion.Invoke(context,["normal",new DomainEventCollection([new EsDailyFramesObservedEvent()]),task])!;
var pending=new TaskCompletionSource<EventLogAppendResult>();var awaiting=Append(pending.Task);
Check(callbacks==0&&!awaiting.IsCompleted);
pending.SetResult(new EventLogAppendResult([new EventLogAssignment(23,1)],DateTime.UtcNow));
Check((await awaiting)[0].EventId==23&&callbacks==1);
foreach(var failure in new Exception[]{new InvalidOperationException("rolled back"),new EventLogCommitOutcomeUnknownException("unknown commit",new IOException())})
{
    try{await Append(Task.FromException<EventLogAppendResult>(failure));throw new Exception("Append failure swallowed");}
    catch(Exception actual)when(ReferenceEquals(actual,failure)){passed++;}
    Check(callbacks==1);
}
try{context.InstallCommittedEventObserver((_,_,_)=>{});throw new Exception("Observer replacement accepted");}catch(InvalidOperationException){passed++;}
var at=DateTime.SpecifyKind(new DateTime(2026,12,24,15,0,0),DateTimeKind.Utc);
var deploymentKey=new CatalogKey(StrategyCatalogKind.Deployment,Guid.NewGuid(),1);
var reference=new FinancialAuthorityReference{DeploymentKey=deploymentKey,ValidUntilUtc=at.AddHours(2)};
var fundLoss=new CapacityLimit(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(3),CapacityMeasure.LossCharge,CapacityUnit.Usd,2500);
var fundAuthority=new FinancialFundAuthority{FundId=3,Reference=new(){ValidUntilUtc=at.AddHours(1)},Limits=[fundLoss],Deployments=[new(reference,[],2000)]};
var book=new FinancialBookConfiguration{PortfolioId=2,Funds=[fundAuthority]};
var financialState=new FinancialAuthorityPreparationSnapshot(book,7,1,"Active",new Dictionary<int,decimal>{{3,43210}});
var sizing=new RiskSizingAuthority(2,3,deploymentKey,"ES.CME.USD",100000,100000,2000,[],[],at.AddMinutes(-1),at.AddHours(3),"Emulator");
var policy=new EsDailyPublishedPortfolioRiskPolicy(EsDailyExecutionPolicy.MorningBull,123,"unchanged-policy","unchanged-hash",sizing,reference);
var refreshed=FinancialPreparedPolicyRefresh.Refresh([policy],financialState,3,at).Single();
Check(refreshed.PayloadJson==policy.PayloadJson&&refreshed.PayloadHash==policy.PayloadHash&&refreshed.Authority==reference&&refreshed.PublishedSourceEventId==123);
Check(refreshed.SizingAuthority.AvailableCash==43210&&refreshed.SizingAuthority.RiskCapital==43210&&refreshed.SizingAuthority.PerTradeLossBudget==2000);
Check(refreshed.SizingAuthority.EvaluatedAtUtc==at&&refreshed.SizingAuthority.ValidUntilUtc==at.AddHours(1));
Check(policy.SizingAuthority.AvailableCash==100000);
Reject(()=>FinancialPreparedPolicyRefresh.Refresh([policy with{SizingAuthority=sizing with{ValidUntilUtc=at}}],financialState,3,at));
Reject(()=>FinancialPreparedPolicyRefresh.Refresh([policy with{SizingAuthority=sizing with{FundId=9}}],financialState,3,at));
long Ns(DateTime utc)=>checked((utc.Ticks-DateTime.UnixEpoch.Ticks)*100);
var lastWave=at.AddMinutes(5);
Check(FinancialPreparedBindingValidity.RequestEnd(Ns(lastWave),at,at.AddHours(1))==lastWave.AddTicks(1));
Reject(()=>FinancialPreparedBindingValidity.RequestEnd(Ns(at.AddMinutes(-1)),at,at.AddHours(1)));
Reject(()=>FinancialPreparedBindingValidity.RequestEnd(Ns(at.AddHours(1)),at,at.AddHours(1)));
Reject(()=>FinancialPreparedBindingValidity.RequestEnd(Ns(lastWave),DateTime.SpecifyKind(at,DateTimeKind.Unspecified),at.AddHours(1)));
Reject(()=>FinancialPreparedBindingValidity.RequestEnd(Ns(lastWave),at,at.AddDays(2)));
var actualCorePath=typeof(EsDailyPaperOwner).Assembly.Location;
using(var actualCoreInput=File.OpenRead(actualCorePath))
{
    var actualCorePin=new TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerPinnedFile(actualCorePath,actualCoreInput.Length,Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(actualCoreInput)));
    var probe=System.Text.Json.JsonSerializer.SerializeToElement(FinancialRootReadinessDiagnostics.VerifyCoreAbi(actualCorePin));
    Check(probe.GetProperty("PrivateAbiVerified").GetBoolean()&&!probe.GetProperty("OwnerInstantiated").GetBoolean());
    Reject(()=>FinancialRootReadinessDiagnostics.VerifyCoreAbi(actualCorePin with{Sha256=new string('0',64)}));
    Reject(()=>FinancialRootReadinessDiagnostics.VerifyCoreAbi(actualCorePin with{Path=actualCorePath+".wrong"}));
}
// Reproduce the normal Microsoft-DI/SimpleInjector lazy crosswire before taking its seal.
// The storage object is metadata-only: no database constructor or SQL is executed.
var sourceContainer=new SimpleInjector.Container();sourceContainer.Options.EnableAutoVerification=false;
var sourceServices=new ServiceCollection();sourceServices.AddSimpleInjector(sourceContainer,o=>o.DisposeContainerWithServiceProvider=false);
var metadataContext=(EventSourceActorDbContext)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(EventSourceActorDbContext));
sourceContainer.RegisterInstance<TomasAI.IFM.Shared.Storage.IObjectRepository<EventSourceActorDbContext>>(metadataContext);
sourceServices.AddSingleton<TomasAI.IFM.Application.Storage.IDbContextFactory>(new TomasAI.IFM.Application.Storage.DbContextFactory(new TomasAI.IFM.Application.Storage.DbContextResolver(type=>sourceContainer.GetInstance(type))));
sourceServices.AddSingleton<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>(_=>metadataContext);
var sourceProvider=sourceServices.BuildServiceProvider();sourceProvider.UseSimpleInjector(sourceContainer);
var prematurelySealed=sourceContainer.GetCurrentRegistrations();
var fromFactory=sourceProvider.GetRequiredService<TomasAI.IFM.Application.Storage.IDbContextFactory>().ActorEventSourceDb;
var fromProvider=sourceProvider.GetRequiredService<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>();
var fromInjector=sourceContainer.GetInstance<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>();
Check(ReferenceEquals(fromFactory,fromProvider)&&ReferenceEquals(fromFactory,fromInjector));
var actualSourceSeal=sourceContainer.GetCurrentRegistrations();
Check(!prematurelySealed.SequenceEqual(actualSourceSeal));
_=sourceContainer.GetInstance<TomasAI.IFM.Application.Storage.IEventSourceActorDbContext>();
Check(actualSourceSeal.SequenceEqual(sourceContainer.GetCurrentRegistrations()));
var originalFailure=new InvalidOperationException("primary construction marker",new IOException("original inner marker"));
var capturedFailure=System.Text.Json.JsonSerializer.SerializeToElement(Ifm.SnapshotFinancialAggregateAdapter.FinancialConstructionPrimaryFailure.Capture(originalFailure));
Check(capturedFailure.GetProperty("CapturedBeforeCleanup").GetBoolean()&&capturedFailure.GetProperty("Chain")[0].GetProperty("Message").GetString()=="primary construction marker"&&capturedFailure.GetProperty("Chain").GetArrayLength()==2);
var failureEvidenceRoot=Path.Combine("D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/financial-build/primary-failure-checks",Guid.NewGuid().ToString("N"));
var failureWriter=typeof(FinancialRootFacade).Assembly.GetType("Ifm.SnapshotFinancialNormalRoot.FinancialRootConstructionPrimaryFailure")!.GetMethod("Preserve",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
failureWriter.Invoke(null,[failureEvidenceRoot,"ProviderComposition",originalFailure]);
failureWriter.Invoke(null,[failureEvidenceRoot,"InjectorComposition",new IOException("cleanup must not replace primary")]);
var preservedFailure=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(failureEvidenceRoot,"financial-root-construction-primary-failure.json")));
Check(preservedFailure.RootElement.GetProperty("Stage").GetString()=="ProviderComposition"&&preservedFailure.RootElement.GetProperty("Chain")[0].GetProperty("Message").GetString()=="primary construction marker");
var progressCadence=new Ifm.SnapshotFinancialAggregateAdapter.FinancialSourceProgressCadence();
Check(progressCadence.Select(100,1000,false));
Check(!progressCadence.Select(1099,1000,false));
Check(progressCadence.Select(1100,1000,false));
Check(progressCadence.Select(1101,1000,true)); // Real prefix/final completion must reach parent even below one second.
Check(!progressCadence.Select(1102,1000,false));
try{progressCadence.Select(1100,1000,false);throw new Exception("Expected timestamp regression rejection");}catch(ArgumentOutOfRangeException){passed++;}
Console.WriteLine($"PASS {passed} focused committed-cache checks; no infrastructure or financial execution.");
