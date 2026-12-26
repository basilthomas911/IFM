using TomasAI.IFM.Application.Api.Server.Core.DependencyInjection;
using Ifm.SnapshotNormalQualification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SimpleInjector;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Shared.Workloads;
using System.Text.Json;
if(args.Length is not(1 or 2)||args.Length==2&&args[1]!="SharedSourceReference"||File.Exists(args[0]))throw new ArgumentException("NEW graph receipt required");
var config=new ConfigurationManager();config[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.DailyFuturesProfile;NormalAuditComponentConfiguration.ApplyProviders(config,new(false));
config["Storage:PostgresConnection"]="Host=127.0.0.1;Port=1;Database=ifm_nonconnecting_graph;Username=graph_only;Password=NonOperationalGraphFixture;Pooling=false;Timeout=1;Command Timeout=1";
config["ConnectionStrings:TradeTickQuoteDbConnection"]="Contact Points=127.0.0.1;Port=1;Default Keyspace=ifm_nonconnecting_graph";
var services=new ServiceCollection();var injector=new Container();services.AddSimpleInjector(injector,o=>o.DisposeContainerWithServiceProvider=false);services.AddSingleton<IConfiguration>(config);services.AddSingleton(config);services.AddLogging();
var now=DateTimeOffset.UtcNow;services.AddEsDailySnapshotNonfinancialRole(new("NormalAudit.GraphOnly.v1","IFM.GraphOnly","Scope.1","ES20270319",new(2026,12,21),"UTC.Physical",now.AddMinutes(1),TimeSpan.FromMinutes(1),TimeSpan.FromSeconds(1),1,4,4,4194304),TimeProvider.System,_=>throw new InvalidOperationException("GRAPH.EVALUATION_NOT_PERMITTED"));
NormalSnapshotFacade? facade=null;NormalAuditGraphInspection? result=null;string? failure=null;var cleanup=new List<string>();
try{var boundary=args.Length==2?NormalQualificationBoundary.RegisterSharedReferenceAuditRoot(services,config,NullLogger.Instance,new GraphEnvironment(),TimeProvider.System,injector):NormalQualificationBoundary.RegisterNormalAuditRoot(services,config,NullLogger.Instance,new GraphEnvironment(),TimeProvider.System,injector);facade=boundary.Build(services);result=facade.InspectCommittedAuditOwners();if(!result.SameProjectorSingleton||!result.SameDeliveryProjector||result.DeniedPortfolioReads!=0||args.Length==2&&result.MicrosoftProjectorRegistrationPresent)throw new InvalidOperationException("GRAPH.ACTUAL_OWNER_IDENTITY");}
catch(Exception error){failure=error.ToString();}
finally{if(facade is not null)try{await facade.DisposeAsync();}catch(Exception error){cleanup.Add(error.ToString());}try{await injector.DisposeAsync();}catch(Exception error){cleanup.Add(error.ToString());}}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);File.WriteAllText(args[0],JsonSerializer.Serialize(new{Schema="IFM.SP11b.NormalAuditGraphProbe.v1",Passed=failure is null&&cleanup.Count==0,Result=result,Failure=failure,CleanupFailures=cleanup,FmpCredentialPresent=Environment.GetEnvironmentVariable("FMP_API_KEY") is not null,Data="Explicit synthetic NONCONNECTING connection metadata; no readiness or successful IO claimed",StrategyEvaluated=false,FinancialLifecycleExecuted=false,InfrastructureInvoked=false,ReferenceMode=args.Length==2?"SharedFactoryWithoutCompatibilityBridge":"FrozenCore2420Compatibility",Source="Actual public normal registration, actual restricted facade, real SI and Microsoft DI factories."},new JsonSerializerOptions{WriteIndented=true}));return failure is null&&cleanup.Count==0?0:2;
sealed class GraphEnvironment:IHostEnvironment{public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="IFM.GraphOnly";public string ContentRootPath{get;set;}=AppContext.BaseDirectory;public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();}
