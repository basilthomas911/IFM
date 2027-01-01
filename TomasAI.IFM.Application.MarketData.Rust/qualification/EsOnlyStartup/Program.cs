using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Rust.Delivery;
using TomasAI.IFM.Application.MarketData.Rust.Host;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.TickAggregation;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.Workloads;
using TomasAI.IFM.Shared.MarketData.Contracts.Historical;

// No hosted service, database, broker, live gateway or financial execution is started.
var checks=0;
void Check(bool value,string reason){if(!value)throw new InvalidDataException(reason);checks++;}
void Blocked(Action action,string reason)
{
    try{action();throw new InvalidDataException(reason);}
    catch(InvalidOperationException error)when(error.Message.StartsWith("WORKLOAD.",StringComparison.Ordinal)){checks++;}
}
var es=new NativeWorkloadScope(TradingWorkloadPolicy.EsOnly);
var full=new NativeWorkloadScope(TradingWorkloadPolicy.Full);
var daily=new NativeWorkloadScope(TradingWorkloadPolicy.DailyFutures);
NativeOwnerGateway Gateway(MarketDataLane lane)=>new(new string('x',32),"fixture.invalid",1,[]);
var options=new DatabentoMarketDataRuntimeOptions{FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3"),Contracts=[]};
DatabentoContractRegistration Row(string id,string root,string dataset,AssetTypeId asset=AssetTypeId.Futures)=>new()
    {DomainContractId=id,RootSymbol=root,ProviderContractName=id,Dataset=dataset,AssetTypeId=asset,OnTheRun=true,Rollover=true};
var persisted=new[]{Row("ES20270319","ES","GLBX.MDP3"),Row("VX20270120","VX","XCBF.PITCH"),Row("VX20270217","VX","XCBF.PITCH"),Row("fixture-option","ES","GLBX.MDP3",AssetTypeId.FuturesOption)};
var requestedGateways=new List<MarketDataLane>();
var demand=es.CreateDemands(persisted,options,lane=>{requestedGateways.Add(lane);return Gateway(lane);});
Check(demand.Length==1&&demand[0].Lane==MarketDataLane.FuturesGlbx&&demand[0].Roots.Length==1&&demand[0].Roots[0].Symbol=="ES"&&demand[0].Roots[0].Count==1,"Persisted inactive records leaked into ES demand");
Check(requestedGateways.SequenceEqual(new[]{MarketDataLane.FuturesGlbx}),"A disabled provider endpoint was requested");
var activation=new List<string>();
foreach(var pass in new[]{"first","repeat","recovery","rollover"})
{
    // ES replacement is selected from the current registry; VX/options remain persisted.
    var selected=pass=="rollover"?persisted.Select(row=>row.RootSymbol=="ES"&&row.AssetTypeId==AssetTypeId.Futures?row with{DomainContractId="ES20270618",ProviderContractName="ESM7"}:row).ToArray():persisted;
    var routes=es.CreateDemands(selected,options,Gateway);
    var plan=es.CreateStartupPlan(routes);
    Check(!plan.ConfigureOptionsBackground,"ES-only enabled options background");
    await plan.ActivateAsync(()=>{activation.Add(pass+":reset");return Task.CompletedTask;},()=>activation.Add(pass+":options"),r=>{Check(r.Length==1&&r[0].Lane==MarketDataLane.FuturesGlbx,"Activation included excluded lane");activation.Add(pass+":ES");return Task.CompletedTask;});
}
Check(activation.Count==8&&!activation.Any(x=>x.EndsWith(":options",StringComparison.Ordinal)),"Excluded background operation executed");
var mixed=full.CreateDemands(persisted,options,Gateway);
Check(mixed.Length==2&&mixed.Any(row=>row.Lane==MarketDataLane.FuturesXcbf),"Full profile lost VX");
Check(full.CreateStartupPlan(mixed).ConfigureOptionsBackground,"Full profile lost options background");
Check(daily.CreateStartupPlan(mixed).ConfigureOptionsBackground,"Existing DailyFutures native behavior changed");
Blocked(()=>es.CreateStartupPlan(mixed),"Mixed direct demand was accepted");
Blocked(()=>es.RequireOptions(),"Options guard failed");
Blocked(()=>es.RequireRoot("VX"),"VX root guard failed");
Blocked(()=>es.RequireContract("VX20270120"),"VX contract guard failed");
Blocked(()=>es.RequireContract("ES20270319-C-7000"),"Option identity passed generic futures guard");
Blocked(()=>es.RequireDataset("Options","GLBX.MDP3"),"Options recovery guard failed");
Blocked(()=>es.RequireDataset("Futures","XCBF.PITCH"),"VX recovery guard failed");
Blocked(()=>es.RequireBroadDefinitions(),"Broad definitions guard failed");
es.RequireContract("ES20270319");es.RequireDataset("Futures","GLBX.MDP3");checks+=2;
MarketDataHistoricalRequest History(string root)=>new(){DataLoadAttemptId=Guid.NewGuid(),Series=[new(){SeriesIdentity=MarketSeriesIdentity.ForFuturesSeries(new(root,"calendar-front","unadjusted",1)),Schema=HistoricalDataSchema.Trades}],StartDate=new(2026,1,1),EndDate=new(2026,1,2),MaximumCostUsd=0,MaximumBytes=1000,RequestedBy="fixture",NormalizationVersion="fixture"};
es.RequireHistorical(History("ES"));checks++;
Blocked(()=>es.RequireHistorical(History("VX")),"VX history guard failed");
Blocked(()=>es.RequireHistorical(History("ES") with{Series=[]}),"Empty historical request passed guard");
var mutable=es.CreateDemands(persisted,options,Gateway);var frozen=es.CreateStartupPlan(mutable);mutable[0].Roots[0]=mutable[0].Roots[0] with{Symbol="VX"};
Check(frozen.Futures[0].Roots[0].Symbol=="ES","Caller mutation changed admitted plan");
var date=new DateOnly(2027,1,4);
var status=new MarketDataBackendStatus(true,date,[
    new("Futures","GLBX.MDP3",Guid.NewGuid(),Guid.NewGuid(),1,true,true,"Healthy",null,date),
    new("Futures","XCBF.PITCH",Guid.NewGuid(),Guid.NewGuid(),1,false,false,"Idle",null,date),
    new("Options","GLBX.MDP3",Guid.NewGuid(),Guid.NewGuid(),1,false,false,"Idle",null,date)]);
var projected=es.Project(status);
Check(projected.Datasets[0]==status.Datasets[0],"Enabled feed status changed");
Check(projected.Datasets.Skip(1).All(row=>!row.Running&&row.Healthy&&row.Lifecycle=="Disabled"),"Disabled feed status is misleading");
Blocked(()=>es.Project(status with{Datasets=[status.Datasets[0],status.Datasets[1] with{Running=true}]}),"Projection masked a running excluded feed");

var descriptors=new ServiceCollection();
var configOnly=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{[TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.EsOnlyProfile}).Build();
descriptors.AddNativeMarketDataBackend(configOnly);
Check(!descriptors.Any(row=>row.ServiceType==typeof(IHostedService)&&row.ImplementationType==typeof(NativeOptionCachePublications)),"Options publication worker was registered");
Check(!descriptors.Any(row=>row.ServiceType==typeof(IHostedService)&&row.ImplementationType==typeof(NativeEvidenceStorageService)),"Options evidence worker was registered");
Check(descriptors.Any(row=>row.ServiceType==typeof(IHostedService)&&row.ImplementationType==typeof(NativeOwnerBackendLifetime)),"Required native Host lifetime is missing");
var nativeConstructorQualified=false;
if(args.Length>0)
{
    var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
        [TradingWorkloadPolicy.ConfigurationKey]=TradingWorkloadPolicy.EsOnlyProfile,["MarketDataHost:Rust:LibraryPath"]=Path.GetFullPath(args[0])}).Build();
    await using var cold=new NativeColdBackend(config,TimeProvider.System,NullLogger<NativeColdBackend>.Instance);
    var registry=new DatabentoContractRegistrationRegistry(persisted,options);
    await using var backend=new NativeDatasetBackend(cold,config,TimeProvider.System,registry,options);
    var actual=backend.Demands(cold);
    Check(actual.Length==1&&actual[0].Roots.Single().Symbol=="ES","Real native Host constructor/demand composition leaked excluded roots");
    Check(backend.Runtime.ReadDatasetOwnerBackendStatus(true).Datasets.All(row=>!row.Running),"Constructor started a provider");
    Blocked(()=>backend.StartAsync(date,mixed,CancellationToken.None),"Mixed direct start unexpectedly completed");
    Check(backend.Runtime.ReadDatasetOwnerBackendStatus(true).Datasets.All(row=>!row.Running),"Rejected start changed provider state");
    nativeConstructorQualified=true;
}
Console.WriteLine(JsonSerializer.Serialize(new{Status="Passed",Checks=checks,NativeConstructorQualified=nativeConstructorQualified,ProviderConnectionsStarted=0,FinancialExecution=false,DevelopmentStarted=false,IN04Deferred=true}));
