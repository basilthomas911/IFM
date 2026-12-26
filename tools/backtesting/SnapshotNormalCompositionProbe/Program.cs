using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Entry;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
if(args.Length!=3||File.Exists(args[2]))throw new ArgumentException("<sealed-worker-manifest> <Development|Production> <new-component-receipt>");
if(args[1] is not("Development" or "Production"))throw new ArgumentException("Explicit normal environment required");
var manifestPin=Pin(args[0]);var manifest=WorkerV2Files.ReadJson<SnapshotConsumedPackageManifest>(args[0],16777216);foreach(var file in manifest.Files)WorkerV2Files.Verify(file);
var owners=new[]{typeof(CoreServiceRegistration).Assembly,typeof(EsDailySnapshotWorkflow).Assembly,typeof(EsDailyStrategySnapshot).Assembly,typeof(SnapshotRuntimeProfiles).Assembly}.Select(assembly=>{
 var actual=Pin(assembly.Location);var name=assembly.GetName().Name!;var expected=manifest.Files.Single(p=>Path.GetFullPath(p.Path).Equals(Path.GetFullPath(manifest.AssemblySelection[name]),StringComparison.OrdinalIgnoreCase));if(actual.Sha256!=expected.Sha256||actual.Bytes!=expected.Bytes)throw new InvalidDataException("NORMAL.COMPONENT.FROZEN_OWNER_CHANGED:"+name);return new{Name=name,Actual=actual,Sealed=expected,Mvid=assembly.ManifestModule.ModuleVersionId};}).ToArray();
var config=new ConfigurationManager();var services=new ServiceCollection();services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddLogging();using var injector=new Container();var environment=new EnvironmentView(args[1]);
var method=typeof(CoreServiceRegistration).GetMethod("RegisterWorkflowServices",BindingFlags.Static|BindingFlags.NonPublic)??throw new MissingMethodException("Exact normal workflow subroot absent");
try{method.Invoke(null,[services,config,NullLogger.Instance,environment,injector,false]);}catch(TargetInvocationException error){throw error.InnerException??error;}
var descriptors=services.Select((d,index)=>new{Ordinal=index,Service=d.ServiceType.FullName,Lifetime=d.Lifetime.ToString(),Keyed=d.IsKeyedService,Implementation=d.IsKeyedService?null:d.ImplementationType?.FullName,Factory=d.IsKeyedService?null:d.ImplementationFactory?.Method.ToString(),Instance=d.IsKeyedService?null:d.ImplementationInstance?.GetType().FullName}).ToArray();
bool Registered<T>()=>services.Any(d=>d.ServiceType==typeof(T));var missing=new List<string>();if(!Registered<IEsDailySnapshotSelectionBinding>())missing.Add(nameof(IEsDailySnapshotSelectionBinding));if(!Registered<IEsDailySnapshotPostDecisionHandoff>())missing.Add(nameof(IEsDailySnapshotPostDecisionHandoff));if(!Registered<IEsDailySnapshotOpeningPreparation>())missing.Add(nameof(IEsDailySnapshotOpeningPreparation));if(!Registered<EsDailyHandoffCapability>())missing.Add(nameof(EsDailyHandoffCapability));
using var provider=services.BuildServiceProvider();var audit=provider.GetRequiredService<IEsDailySnapshotDecisionSink>();var consumer=provider.GetRequiredService<IEsDailySnapshotCommandConsumer>();var dispatcher=provider.GetRequiredService<IEsDailySnapshotCommandDispatcher>();var limits=provider.GetRequiredService<EsDailyCanonicalLimits>();
string[] auditKeys=["MaximumItems","MaximumBytes","MaximumEvaluations","MaximumTrackingBytes","MaximumDiagnostics","AppendTimeoutMilliseconds","AppendJoinTimeoutMilliseconds","ShutdownTimeoutMilliseconds"];
var auditMissing=auditKeys.Where(key=>config["AppSettings:EsDailySnapshot:Audit:"+key] is null).ToArray();
var report=new{Contract="IFM.SP11b.NormalWorkflowSubrootComponent.v1",Scope="ActualFrozenNormalWorkflowRegistration_NotFullHostQualification",Environment=args[1],ConfigurationSource="ControlledEmptyConfiguration_NoMachineEnvironmentOverlay",SealedManifest=manifestPin,Owners=owners,RegistrationMethod=new{Owner=method.DeclaringType!.FullName,method.Name,method.MetadataToken},ServiceDescriptors=descriptors,DeferredHostedServices=descriptors.Where(d=>d.Service==typeof(IHostedService).FullName).ToArray(),ResolvedAllowlist=new[]{audit.GetType().FullName,consumer.GetType().FullName,dispatcher.GetType().FullName,limits.GetType().FullName},MissingNormalBindings=missing,MissingExplicitAuditConfiguration=auditMissing,ActualAuditUnavailable=audit is EsDailyUnavailableAuditSink,NormalTransportBytes=limits.MaxBytes,SharedEconomicFactoryOwner=Pin(typeof(EsDailySnapshotWorkflowRegistration).Assembly.Location),NormalCompositionReady=missing.Count==0&&auditMissing.Length==0,HostedServicesConstructed=0,HostedServicesStarted=0,StrategyEvaluations=0,FinancialAdaptersResolved=0,DatabaseOperations=0,FeedOperations=0,FullNormalHostQualified=false,DevelopmentStarted=false,FinancialLifecycleRun=false};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);File.WriteAllBytes(args[2],JsonSerializer.SerializeToUtf8Bytes(report,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine($"Normal workflow subroot: {descriptors.Length} descriptors; {missing.Count} required bindings missing, {auditMissing.Length} audit keys absent. No host/evaluation started.");
static WorkerPinnedFile Pin(string path){path=Path.GetFullPath(path);var bytes=File.ReadAllBytes(path);return new(path,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));}
sealed class EnvironmentView(string environment):IHostEnvironment{public string EnvironmentName{get;set;}=environment;public string ApplicationName{get;set;}="IFM.NormalComposition.Component";public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
