using System.Collections.Immutable;
using System.Globalization;
using MessagePack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public sealed record EsDailyFinancialPublicationRequest(string Namespace,string Scope,string Contract,DateOnly Session);
/// <summary>Memory-only capture dependency with bounded immutable publications and explicit missing replacements.</summary>
public sealed class EsDailySnapshotFinancialMemory
{
 readonly object gate=new();readonly HashSet<EsDailyFinancialPublicationRequest> requests=[];
 readonly Dictionary<EsDailyFinancialPublicationRequest,ImmutableArray<EsDailySnapshotAuxiliaryPublication>> publications=[];
 public void Schedule(EsDailyFinancialPublicationRequest request){lock(gate)if(requests.Count<64||requests.Contains(request))requests.Add(request);}
 public EsDailyFinancialPublicationRequest[] Requests(){lock(gate)return requests.ToArray();}
 /// <summary>Release this exact completed request after its publishers/readers join.
 /// Other Runs and the resident financial owner remain available.</summary>
 public void Retire(EsDailyFinancialPublicationRequest request)
 {ArgumentNullException.ThrowIfNull(request);lock(gate){requests.Remove(request);publications.Remove(request);}}
 public EsDailySnapshotAuxiliaryPublication? Read(EsDailyFinancialPublicationRequest request,long cut){lock(gate)return publications.TryGetValue(request,out var versions)?versions.LastOrDefault(v=>v.AvailableNs<=cut):null;}
 public void Publish(EsDailyFinancialPublicationRequest request,EsDailySnapshotAuxiliaryPublication value){lock(gate){if(!publications.ContainsKey(request)&&publications.Count>=64)return;publications[request]=publications.GetValueOrDefault(request,[]).Append(value).TakeLast(8).ToImmutableArray();}}
}
/// <summary>Background observation of the genuine existing financial-owner cache. No database or financial effects.</summary>
public sealed class EsDailySnapshotFinancialOwner(IServiceProvider services,IConfiguration config,TimeProvider clock,
 EsDailySnapshotPreparationMemory preparation,EsDailySnapshotFinancialMemory memory,ILogger<EsDailySnapshotFinancialOwner> logger,IHostEnvironment environment):BackgroundService
{
 protected override async Task ExecuteAsync(CancellationToken token)
 {
  if(clock is TomasAI.IFM.Shared.Time.IMessageFrameClockIdentity)return;
  using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(500));
  do{foreach(var context in preparation.Requests())memory.Schedule(new(config["AppSettings:EsDailySnapshot:Namespace"]??"IFM."+environment.EnvironmentName,config["AppSettings:EsDailySnapshot:EvaluationScopeId"]??"ES.Daily.StrategyWorkflow.v1",context.Item1,context.Item2));
   foreach(var request in memory.Requests())try{Refresh(request);}catch(Exception e){logger.LogDebug("Snapshot financial source unavailable: {Reason}",e.GetType().Name);PublishMissing(request);}}
  while(await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
 }
 long Now()=>checked((clock.GetUtcNow().UtcDateTime.Ticks-DateTime.UnixEpoch.Ticks)*100);
 void PublishMissing(EsDailyFinancialPublicationRequest request)=>memory.Publish(request,EsDailySnapshotFinancialProjection.Missing(request,Now()));
 public void Refresh(EsDailyFinancialPublicationRequest request)
 {
  var now=clock.GetUtcNow().UtcDateTime;var available=Now();
  var reader=services.GetService<IPortfolioDecisionStateReader>();var prepared=preparation.Read(request.Contract,request.Session,available);
  var scope=prepared?.WorkflowTargets?.Values.Select(t=>t.Extensions.GetValueOrDefault("ES.Daily.ResolvedPortfolioParameters.v1")).OfType<EsDailyCanonicalValue.Map>().FirstOrDefault();
  if(scope is null){PublishMissing(request);return;}
  int Id(string name)=>scope.Entries.Single(e=>e.Key==name).Value is EsDailyCanonicalValue.Integer n?int.Parse(n.Value,CultureInfo.InvariantCulture):0;
  var portfolio=Id("portfolioId");var fund=Id("fundId");
  var expectedAccount=scope.Entries.Single(e=>e.Key=="accountAlias").Value as EsDailyCanonicalValue.String;
  if(portfolio<=0||fund<=0||reader is null||!reader.TryAcquire(portfolio,fund,now,out var state)||state is null||prepared?.WorkflowTargets is null||expectedAccount?.Value!=state.Book.ExecutionAccountReference){PublishMissing(request);return;}
  memory.Publish(request,EsDailySnapshotFinancialProjection.Create(request,state,fund,prepared.WorkflowTargets,Now()));
 }
}

/// <summary>Exact owner generation projection; absent scopes or authority remain unavailable.</summary>
public static class EsDailySnapshotFinancialProjection
{
 static EsDailyField<T> P<T>(T v)where T:class=>EsDailyField<T>.Present(v);
 static EsDailyField<EsDailyNumber> N(long n)=>P(new EsDailyNumber(EsDailyNumericType.Int64,"nanoseconds","PortfolioDecisionFinancialState.v1",ExactText:n.ToString(CultureInfo.InvariantCulture)));
 static string Text(EsDailyCanonicalValue.Map map,string key)=>map.Entries.Single(p=>p.Key==key).Value is EsDailyCanonicalValue.String text?text.Value:throw new InvalidDataException("Actual product scope unavailable.");
 static bool HasStoneXFunding(EsDailySnapshotAuxiliaryTarget target)
 {
  var configuration=target.Configuration?.Value;
  if(configuration?.FundingPolicy is not{Status:EsDailyFieldStatus.Present,Value:EsDailyFundingRecipeContract.StoneXPolicyId}||
   !target.Extensions.TryGetValue(EsDailyFundingRecipeContract.ExtensionKey,out var node)||node is not EsDailyCanonicalValue.Map metadata)return false;
  var entries=metadata.Entries;
  bool Has(string key,EsDailyCanonicalValue value)=>entries.Count(p=>p.Key==key)==1&&entries.Single(p=>p.Key==key).Value==value;
  bool Amount(EsDailyField<EsDailyNumber> field,decimal expected)=>field is{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Decimal,Unit:"USD/contract",BitsHex:null} number}&&
   decimal.TryParse(number.ExactText,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)&&amount==expected;
  return Has("schema",new EsDailyCanonicalValue.String(EsDailyFundingRecipeContract.SchemaName))&&
   Has("recipeId",new EsDailyCanonicalValue.String(EsDailyFundingRecipeContract.StoneXPolicyId))&&
   Has("version",new EsDailyCanonicalValue.Integer("1"))&&Has("status",new EsDailyCanonicalValue.String("Candidate"))&&
   Has("suppliesTradingAuthority",new EsDailyCanonicalValue.Boolean(false))&&
   Amount(configuration.MinimumMarginPerContract,1450m)&&Amount(configuration.RequiredCapitalPerContract,EsDailyFundingRecipeContract.StoneXRequiredCapital);
 }
 public static EsDailySnapshotAuxiliaryPublication Missing(EsDailyFinancialPublicationRequest r,long available)=>new(r.Namespace,r.Scope,r.Contract,r.Session.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),"PortfolioDecisionFinancialState/Unavailable",available,0,Enum.GetValues<EsDailyStrategyCode>().ToImmutableDictionary(t=>t,_=>new EsDailySnapshotAuxiliaryTarget{Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,new EsDailyCanonicalValue.Null())}));
 public static EsDailySnapshotAuxiliaryPublication Create(EsDailyFinancialPublicationRequest r,PortfolioDecisionFinancialState state,int fundId,ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget> prepared,long available)
 {
  var missing=Missing(r,available);var book=state.Book;var fund=book.Funds.SingleOrDefault(f=>f.FundId==fundId);var balance=state.Funds.SingleOrDefault(f=>f.FundId==fundId);
  var observed=DateTime.UnixEpoch.AddTicks(available/100);
  if(book.PortfolioId<=0||state.FinancialRevision<=0||state.CapturedAtUtc.Kind!=DateTimeKind.Utc||state.CapturedAtUtc>observed||state.ValidUntilUtc<=observed||!book.MigrationQualified||fund is not{CanSpend:true}||balance is null||book.Environment!="Emulator"||book.Currency!="USD"||string.IsNullOrWhiteSpace(book.ExecutionAccountReference))return missing;
  var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(state,EsDailySnapshotJson.CreateOptions())));
  var receipt=new EsDailySourceReceipt{SourceId=P("PortfolioDecisionFinancialState/"+book.PortfolioId),SourceVersion=P("PortfolioDecisionFinancialState.v1"),StreamId=P(book.PortfolioId.ToString(CultureInfo.InvariantCulture)),StreamRevision=P(new EsDailyNumber(EsDailyNumericType.Int64,"revision","PortfolioDecisionFinancialState.v1",ExactText:state.FinancialRevision.ToString(CultureInfo.InvariantCulture))),SourceEpoch=P(book.AuthorityEpoch.ToString(CultureInfo.InvariantCulture)),ObservedNs=N(checked((state.CapturedAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100)),AvailableNs=N(available),PayloadSha256=P(hash),ClockDomain=P("UTC")};
  var targets=missing.Targets.ToBuilder();
  foreach(var pair in prepared){var target=pair.Value;var deploymentText=target.Catalog?.Value?.DeploymentId.Value;
   var deployment=fund.Deployments.SingleOrDefault(d=>TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionContracts.KeyText(d.Reference.DeploymentKey)==deploymentText);
   if(deployment is null||deployment.MaximumRiskPerTrade<=0||deployment.Reference.ValidUntilUtc<=observed||!target.Extensions.TryGetValue("ES.Daily.ResolvedProduct.v1",out var productValue)||productValue is not EsDailyCanonicalValue.Map product)continue;
   var limits=fund.Limits.Concat(deployment.Limits).ToImmutableArray();
   var fundLoss=limits.SingleOrDefault(l=>l.ScopeKind==CapacityScopeKind.Fund&&l.ScopeKey==FinancialScopeKeys.Fund(fundId)&&l.Measure==CapacityMeasure.LossCharge&&l.Unit==CapacityUnit.Usd);
   var gross=limits.SingleOrDefault(l=>l.ScopeKind==CapacityScopeKind.Fund&&l.ScopeKey==FinancialScopeKeys.Fund(fundId)&&l.Measure==CapacityMeasure.GrossContracts&&l.Unit==CapacityUnit.Contracts);
   // The snapshot assesses one strategy unit; its genuine fund scope may fund
   // several physical contracts only under the explicit prepared StoneX recipe.
   var maximumContracts=HasStoneXFunding(target)?15:1;
   if(fundLoss is not{Enabled:true}||gross is not{Enabled:true}||gross.Maximum<1||gross.Maximum>maximumContracts||
    decimal.Truncate(gross.Maximum)!=gross.Maximum||limits.Select(l=>(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit)).Distinct().Count()!=limits.Length)continue;
   var expiry=new[]{state.ValidUntilUtc,fund.Reference.ValidUntilUtc,deployment.Reference.ValidUntilUtc}.Min();if(expiry<=observed)continue;
   var authority=new RiskSizingAuthority(book.PortfolioId,fundId,deployment.Reference.DeploymentKey,FinancialScopeKeys.Underlying(Text(product,"symbol"),Text(product,"exchange"),Text(product,"currency")),balance.AvailableCash,Math.Max(0,balance.AvailableCash),Math.Min(fundLoss.Maximum,deployment.MaximumRiskPerTrade),limits,balance.Usage.ToImmutableArray(),state.CapturedAtUtc,expiry,book.Environment);
   if(!EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(authority))continue;
   var captured=new EsDailyCapturedRiskAuthority(r.Namespace,r.Scope,r.Contract,book.ExecutionAccountReference,"PortfolioDecisionFinancialState.v1","Recorded",true,receipt,authority);
   targets[pair.Key]=new(){Extensions=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty.Add(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(captured))};
  }
  return missing with{SourceId="PortfolioDecisionFinancialState/"+state.FinancialRevision,EffectiveFromNs=0,Targets=targets.ToImmutable()};
 }
}
