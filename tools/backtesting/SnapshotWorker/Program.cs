using Ifm.SnapshotWorker;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.EsDailySnapshot;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
var physicalObservations=new SnapshotPhysicalObservations(TimeProvider.System,32);var startupObservation=physicalObservations.Measure("StartupSetupAndBinding");
var bindingQualification=args.Length==3&&args[0]=="--qualify-bindings";
if(args.Length!=2&&!bindingQualification)throw new ArgumentException("<owned invocation path> <expected invocation sha256>");
var invocationPath=Path.GetFullPath(args[bindingQualification?1:0]);var invocationPin=new WorkerPinnedFile(invocationPath,new FileInfo(invocationPath).Length,args[bindingQualification?2:1]);WorkerV2Files.Verify(invocationPin);
var invocation=WorkerV2Files.ReadJson<SnapshotWorkerInvocation>(invocationPath,1024*1024);var profile=JsonSerializer.Deserialize<SnapshotRuntimeProfileManifest>(WorkerV2Files.Read(invocation.ProfileManifest.Path),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Snapshot profile required");var transport=profile.TransportLimits??throw new InvalidDataException("Explicit transport limits required");var limits=new EsDailyCanonicalLimits(transport.MaximumDepth,transport.MaximumSnapshotBytes,transport.MaximumCollectionCount);
using var control=new SnapshotWorkerControlOwner(invocationPin,limits,componentQualification:bindingQualification); // BootstrapReady mandatory, financial/timer gate enforced before effects.
control.RequireLoadedOwner(System.Reflection.Assembly.GetExecutingAssembly());
control.RequireLoadedOwner(typeof(EsDailySnapshotWorkflowRegistration).Assembly);
control.RequireLoadedOwner(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotWorkflow).Assembly);
if(bindingQualification){
 var allowed=new HashSet<string>(new[]{"SystemRoot","WINDIR","COMSPEC","PATH","TEMP","TMP","DOTNET_ENVIRONMENT","ASPNETCORE_ENVIRONMENT"},StringComparer.OrdinalIgnoreCase);var extra=Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k=>!allowed.Contains(k)).ToArray();if(extra.Length!=0)throw new InvalidDataException("SNAPSHOT.BINDING_PROBE.EXECUTABLE_CREDENTIAL_OR_UNDECLARED_ENVIRONMENT");
 var a=control.Binding.Manifest.Audit!;await using var sink=new EsDailyBoundedAuditSink((_,_)=>throw new InvalidOperationException("No source append permitted in binding-only proof"),new(a.MaximumItems,a.MaximumBytes,a.MaximumEvaluations,a.MaximumTrackingBytes,a.MaximumDiagnostics,TimeSpan.FromMilliseconds(a.AppendTimeoutMilliseconds),TimeSpan.FromMilliseconds(a.AppendJoinTimeoutMilliseconds),TimeSpan.FromMilliseconds(a.ShutdownTimeoutMilliseconds)),limits,control.Owner.PhysicalTime);
 using var selected=new SnapshotSelectionLeaseOwner(control.Binding,control.Owner).CreateCoordinator(limits);var c=control.Binding.Manifest.Collector;var prepared=new EsDailySnapshotOpeningHandoff(new EsDailySnapshotOpeningPreparation(),control.Binding.Capability,c.MaximumItems,c.MaximumBytes,_=>throw new InvalidOperationException("No strategy evaluation permitted in binding-only proof"));
 var actual=EsDailySnapshotWorkflowRegistration.Create(sink,limits,()=>checked((control.Owner.PhysicalTime.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100),"UTC.Physical",selected,prepared);
 var core=typeof(EsDailySnapshotWorkflowRegistration).Assembly;var domain=actual.GetType().Assembly;
 startupObservation.Dispose();
 var proof=new{Version=1,PhysicalPhases=physicalObservations.Snapshot(),DurationAuthority="PhysicalMonotonic",Scope="ActualSharedFactoryBindingsOnly_NoBusinessAdmission",control.RunId,control.Generation,ProfileManifestSha256=control.Binding.ManifestSha256,ActualConsumer=actual.GetType().FullName,Core=new{Path=core.Location,Sha256=WorkerV2Files.Hash(File.ReadAllBytes(core.Location)),Mvid=core.ManifestModule.ModuleVersionId},Domain=new{Path=domain.Location,Sha256=WorkerV2Files.Hash(File.ReadAllBytes(domain.Location)),Mvid=domain.ManifestModule.ModuleVersionId},SelectionOwner=selected.GetType().FullName,Handoff=prepared.GetType().FullName,FinancialAdapterBound=false,ExecutableFinancialCredentialsBound=false,FinancialEffectAttempts=0,StrategyEvaluations=0,PreparedRequests=prepared.Collected.Length,SourceWrites=sink.Status.Committed,control.Binding.Manifest.Collector,IntegratedReadinessPublished=false};
 control.WriteOwnedEvidence("snapshot-binding-qualification.json",JsonSerializer.SerializeToUtf8Bytes(proof),control.Owner.Profile.ResponseBytes);if(!await control.JoinAsync())throw new InvalidOperationException("Binding-only physical join failed");return 0;
}
EventSourceActorDbContext? source=null;EsDailyBoundedAuditSink? audit=null;SnapshotBoundedAuditDelivery? projectionDelivery=null;CancellationTokenSource? lifetime=null;Task? commands=null;var successful=false;var historicalGroups=new List<SnapshotHistoricalResolvedGroup>();var scenarioResults=new SnapshotScenarioGroupResults(control.Binding.Manifest.Selection.MaximumGroups);long workflowGroups=0,collectorBytes=0,historicalReadbackRows=0;var workflowObservation=(IDisposable?)null;var appendMetrics=new SnapshotAuditDelegateMetrics(control.Owner.PhysicalTime);SnapshotPreparedEvidenceWriter? preparedEvidence=null;
try{
if(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")!="Backtesting"||Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")!="Backtesting")throw new InvalidDataException("SNAPSHOT.WORKER.EXPLICIT_BACKTEST_CREDENTIAL_ENVIRONMENT_REQUIRED");
var binding=WorkerV2Files.ReadJson<SnapshotStorageRuntimeBinding>(invocation.RuntimeBindings.Path,65536);
var storage=new SnapshotSourceOwnedStorage(control.Binding,control.Owner,binding.CredentialFreeSourceDsn,binding.Request);var verifiedSource=await storage.Transactions.VerifyAsync();
await control.Owner.RunIoAsync(async _=>{await new EventSourceSchemaDb(storage.Settings,NullLogger<DbProvider>.Instance).CreateAllAsync();await new EsDailySnapshotSchemaDb(storage.Settings,NullLogger<DbProvider>.Instance).CreateAllAsync();return true;},control.StartupCancellation);
var repositories=new Dictionary<Type,object>();var factory=new DbContextFactory(new DbContextResolver(type=>repositories[type]));source=new EventSourceActorDbContext(storage.Settings,factory,NullLogger<DbProvider>.Instance);repositories.Add(typeof(IObjectRepository<EventSourceActorDbContext>),source);
var delivery=new SnapshotInProcessAuditDelivery(storage.Transactions,source.DbReader,control.Owner,limits);projectionDelivery=new SnapshotBoundedAuditDelivery(control.Binding.Manifest.Projection??throw new InvalidDataException("SNAPSHOT.PROJECTION.EXPLICIT_LIMITS_REQUIRED"),delivery.PublishAsync,control.Owner.PhysicalTime);await projectionDelivery.StartAsync();var append=new EsDailySnapshotAuditAppender(source.DbWriter,projectionDelivery);var budget=control.Binding.Manifest.Audit!;
audit=new EsDailyBoundedAuditSink((value,token)=>appendMetrics.ObserveAsync(()=>append.TryAppendAsync(value,token),receipt=>receipt.Committed!=true||receipt.FailureCategory is not null),new(budget.MaximumItems,budget.MaximumBytes,budget.MaximumEvaluations,budget.MaximumTrackingBytes,budget.MaximumDiagnostics,TimeSpan.FromMilliseconds(budget.AppendTimeoutMilliseconds),TimeSpan.FromMilliseconds(budget.AppendJoinTimeoutMilliseconds),TimeSpan.FromMilliseconds(budget.ShutdownTimeoutMilliseconds)),limits,control.Owner.PhysicalTime);await audit.StartAsync();
var lease=new SnapshotSelectionLeaseOwner(control.Binding,control.Owner);using var selection=lease.CreateCoordinator(limits);
var collector=control.Binding.Manifest.Collector;var handoff=new EsDailySnapshotOpeningHandoff(new EsDailySnapshotOpeningPreparation(),control.Binding.Capability,collector.MaximumItems,collector.MaximumBytes,_=>{});
preparedEvidence=new(collector.MaximumItems,collector.MaximumBytes,control.WriteOwnedEvidence);
var session=control.BindSharedConsumer(_=>EsDailySnapshotWorkflowRegistration.Create(audit,limits,()=>checked((control.Owner.PhysicalTime.GetUtcNow().UtcTicks-DateTime.UnixEpoch.Ticks)*100),"UTC.Physical",selection,handoff),limits);
startupObservation.Dispose();lifetime=new CancellationTokenSource();commands=control.RunCommandsAsync(lifetime.Token);
 var start=control.WaitForInitialStartAsync(control.StopAdmission);var first=await Task.WhenAny(start,commands);if(first==commands)await commands;await start;
 if(control.Case.Scenario.IsDefaultOrEmpty)throw new InvalidDataException("SNAPSHOT.SCENARIO.EXPLICIT_ITEMS_REQUIRED");
 workflowObservation=physicalObservations.Measure("SharedWorkflowSequence");
 long frame=0;foreach(var item in control.Case.Scenario.OrderBy(i=>Integer(i.EventNs,"ns")).ThenBy(i=>i.Priority).ThenBy(i=>Integer(i.SourceSequence,"ordinal")).ThenBy(i=>i.ItemId,StringComparer.Ordinal)){
  await control.RequireAsync(WorkerEpochEffect.ReadSource,control.StopAdmission);
  ImmutableArray<EsDailyStrategySnapshot> snapshots;SnapshotHistoricalResolvedGroup? historical=null;
  if(control.Case.Profile!=EsDailyProfile.SnapshotWorkflowResearchComparison&&item.Kind=="EvaluateSnapshotGroup"&&item.Input is EsDailyCanonicalValue.String groupId&&item.ReleaseAfterBarrier is null)snapshots=control.Case.Snapshots.Where(s=>s.Identity.GroupId==groupId.Value).ToImmutableArray();else if(item.Kind==EsDailyHistoricalScenarioCodec.ScenarioKind){historical=SnapshotHistoricalGroupBinding.Resolve(control.Case,control.Binding,item,control.ReadSourceArtifact,limits);snapshots=historical.Snapshots;}else throw new NotSupportedException("SNAPSHOT.SCENARIO.ITEM_OR_EFFECT_BARRIER_NOT_QUALIFIED");
  var mapped=control.Clock.Advance(Integer(item.EventNs,"ns"),frame+1);
  control.PrepareScenarioFrame(new(control.Clock.GetUtcNow(),frame+1,"SuppliedSnapshot",Integer(item.SourceSequence,"ordinal"),0,"AdmittedSnapshot",[new("SuppliedSnapshot",Integer(item.SourceSequence,"ordinal"))]));
  var actual=await session.EvaluateGroupAsync(snapshots,control.Case.Clock,item.ItemId,control.StopAdmission);preparedEvidence.Persist(handoff.Collected);collectorBytes=preparedEvidence.Bytes;var disposition=scenarioResults.Accept(snapshots,actual);
  if(disposition.Evaluated){if(historical is not null)historicalGroups.Add(historical);workflowGroups++;}control.ObserveQuiescentBoundary(new(control.Clock.GetUtcNow(),++frame,"SuppliedSnapshot",Integer(item.SourceSequence,"ordinal"),0,disposition.BoundaryKind,[new("SuppliedSnapshot",Integer(item.SourceSequence,"ordinal"))]));
 }
 control.WriteOwnedEvidence("snapshot-scenario-deliveries.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,EvaluatedGroups=scenarioResults.EvaluatedGroups,DuplicateGroupsSuppressed=scenarioResults.DuplicateGroups,AcceptanceQualified=false,DuplicateCreatesNoNewWorkflow=true}),control.Owner.Profile.ResponseBytes);
 workflowObservation.Dispose();workflowObservation=null;
 using(var drainObservation=physicalObservations.Measure("StrategyAuditDrain")){using var drain=CancellationTokenSource.CreateLinkedTokenSource(control.StopAdmission);drain.CancelAfter(TimeSpan.FromMilliseconds(control.Binding.Manifest.Audit!.ShutdownTimeoutMilliseconds));await audit.DrainAsync(drain.Token);await projectionDelivery.DrainAsync(drain.Token);await projectionDelivery.StopAsync(drain.Token);}
 var historicalReader=new SnapshotHistoricalAuditReadbackReader(storage.Transactions,control.Owner,control.Binding,limits);foreach(var historical in historicalGroups){var observed=await historicalReader.ReadAsync(historical,new(control.RunId,control.Generation,control.Binding.ManifestSha256,invocation.Package.Sha256),verifiedSource,control.StopAdmission);historicalReadbackRows+=observed.Readback.RecordedDecisions.Length;control.WriteOwnedEvidence("research-audit-"+historical.Input.SnapshotGroupSha256+".json",observed.Utf8.ToArray(),control.Owner.Profile.ResponseBytes);if(!observed.Readback.MissingOrConflictingEvidence.IsEmpty)throw new InvalidDataException("RESEARCH.AUDIT_READBACK_INCOMPLETE");}
 successful=audit.Status.Dropped==0&&audit.Status.AppendUnconfirmed==0&&audit.Status.UnjoinedAppends==0&&projectionDelivery.Status.Joined&&projectionDelivery.Status.Failed==0&&projectionDelivery.Status.Rejected==0&&projectionDelivery.Status.Accepted==projectionDelivery.Status.Projected&&projectionDelivery.Status.Accepted==audit.Status.Committed;control.CompleteScenario(successful);
}catch(Exception error){
 control.WriteOwnedEvidence("snapshot-failure.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Category=error.GetType().Name,Code=control.Owner.Snapshot().Failure?.Code??"SNAPSHOT.WORKER.TECHNICAL_INCOMPLETE",BusinessNoTrade=false,AcceptanceQualified=false}),control.Owner.Profile.ResponseBytes);successful=false;
}finally{
 startupObservation.Dispose();workflowObservation?.Dispose();using var shutdownObservation=physicalObservations.Measure("ShutdownAndPhysicalJoin");
 try{if(audit is not null)await audit.StopAsync();}catch{successful=false;}
 try{if(projectionDelivery is not null)await projectionDelivery.StopAsync();}catch{successful=false;}
 try{if(source is not null&&(projectionDelivery is null||projectionDelivery.Status.Joined))await control.Owner.RunCleanupAsync(async _=>{await ((IAsyncDisposable)source).DisposeAsync();return true;});}catch{successful=false;}
 try{successful&=await control.JoinAsync();}catch{successful=false;}
 if(lifetime is not null){await lifetime.CancelAsync();try{if(commands is not null)await commands.WaitAsync(TimeSpan.FromSeconds(control.Owner.Profile.JoinSeconds));}catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}catch{successful=false;}lifetime.Dispose();}
 try{if(audit is not null)await audit.DisposeAsync();}catch{successful=false;}
 shutdownObservation.Dispose();control.WriteOwnedEvidence("snapshot-physical-observations.json",JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Phases=physicalObservations.Snapshot(),DurationAuthority="PhysicalMonotonic",InputBytes=invocation.Case.Bytes,WorkflowGroupsCompleted=workflowGroups,DuplicateGroupsSuppressed=scenarioResults.DuplicateGroups,HistoricalReadbackRows=historicalReadbackRows,CollectorBytes=collectorBytes,PreparedEvidenceCount=preparedEvidence?.Count??0,ActualAppendAndProjection=appendMetrics.Snapshot(),Projection=projectionDelivery?.Status,Audit=audit?.Status,LowLevelSqlStatementCount=(long?)null,LowLevelSqlObservation="NotInstrumented",ProfileSha256=control.Binding.ManifestSha256,PackageSha256=invocation.Package.Sha256}),control.Owner.Profile.ResponseBytes);
}
return successful?0:2;
static long Integer(EsDailyNumber n,string unit)=>n.NumericType==EsDailyNumericType.Int64&&n.Unit==unit&&long.TryParse(n.ExactText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var value)?value:throw new InvalidDataException("Exact scenario number/unit required");
public sealed record SnapshotStorageRuntimeBinding(RuntimeBindingRequest Request,string CredentialFreeSourceDsn);
