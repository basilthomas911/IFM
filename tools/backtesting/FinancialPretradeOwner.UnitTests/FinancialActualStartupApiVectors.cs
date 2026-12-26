using System.Reflection;
using TomasAI.IFM.Application.Api.Nats.Client;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Portfolio.Shared.Identities;
using TomasAI.IFM.Domain.Portfolio.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.Reference.Services;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;

// No actor, socket, database, service or financial authority is supplied. The
// unchanged client constructs its genuine subject; the producer stops there.
public static class FinancialActualStartupApiVectors
{
 public sealed record Vector(string Step,string ProducerMethod,string Subject);
 public class RecordingProducer:DispatchProxy
 {
  public string Step="";
  public List<Vector> Vectors=[];
  public int SentinelThrows;
  protected override object? Invoke(MethodInfo? method,object?[]? args)
  {
   var rawSubject=args?.FirstOrDefault(x=>x is ActorSubject)
    ??args?.Select(x=>x?.GetType().GetProperty("Subject")?.GetValue(x)).FirstOrDefault(x=>x is ActorSubject);
   var subject=(ActorSubject)(rawSubject??throw new InvalidDataException("ACTUAL_SUBJECT_REQUIRED"));
   Vectors.Add(new(Step,method!.Name,$"{subject.ActorType}.{subject.Name}.{subject.Verb}.{subject.EntityId}"));
   SentinelThrows++;
   throw new StopBeforeTransport();
  }
 }
 sealed class StopBeforeTransport:Exception;
 public static async Task<Vector[]> CaptureAsync()
 {
  var producer=DispatchProxy.Create<IActorProducer,RecordingProducer>();var recorder=(RecordingProducer)(object)producer;
  async Task Capture(string name,Func<Task> action)
  {
   recorder.Step=name;var before=recorder.Vectors.Count;var stopped=recorder.SentinelThrows;
   // Some unchanged clients convert the thrown producer error into their normal
   // failed ServiceResult. Both paths must still have hit our actual stop once.
   try{await action();}catch(StopBeforeTransport){}
   if(recorder.Vectors.Count!=before+1||recorder.SentinelThrows!=stopped+1)throw new InvalidDataException("ONE_ACTUAL_REQUEST_STOP_REQUIRED:"+name);
  }
  var queries=new PortfolioQueryApi(producer);
  var portfolio=new PortfolioCommandApi(producer);var fund=new PortfolioFundCommandApi(producer,queries);var policy=new PortfolioFinancialPolicyCommandApi(producer,queries);var financial=new PortfolioFinancialApi(producer);var parameters=new ParameterSetsApi(producer);
  const int p=101,f=701;var id=Guid.Parse("dd65768c-6c05-4f67-bb53-e8332532c762");
  await Capture("Portfolio.Create",async()=>await portfolio.CreatePortfolioAsync(new(){PortfolioId=p},id));
  await Capture("Policy.Create",async()=>await policy.CreatePolicyAsync(new(){PortfolioId=p,PolicyId=1},id));
  await Capture("Policy.ActivateAndAssign",async()=>await policy.ActivateAndAssignAsync(new(p,1),1,1,1));
  await Capture("Fund.Create",async()=>await fund.CreateFundMandateAsync(new(){PortfolioId=p,FundId=f},id));
  await Capture("Portfolio.AddFund",async()=>await portfolio.AddFundAsync(new(p,f),1));
  await Capture("Fund.AssignTradeTemplate",async()=>await fund.AssignTradeTemplateAsync(new(){PortfolioId=p,FundId=f},1));
  await Capture("Portfolio.Allocation",async()=>await portfolio.DelegateAllocationAsync(new(){PortfolioId=p,FundId=f},1));
  await Capture("Portfolio.RiskEnvelope",async()=>await portfolio.DelegateRiskEnvelopeAsync(new(){PortfolioId=p,FundId=f},1));
  await Capture("Portfolio.Active",async()=>await portfolio.ChangePortfolioStateAsync(new(p),1,PortfolioOperatingState.Active,"NoIO route probe"));
  await Capture("Fund.Active",async()=>await fund.ChangeFundStateAsync(new(p,f),1,FundOperatingState.Active,"NoIO route probe"));
  var scope=new FinancialReadScope{PortfolioId=p,FundId=f};
  await Capture("Financial.Configuration",async()=>await financial.GetFinancialLedgerConfigurationAsync(scope,new()));
  await Capture("Financial.Balances",async()=>await financial.GetAccountBalancesAsync(scope,new()));
  await Capture("Financial.TrialBalance",async()=>await financial.GetTrialBalanceAsync(scope,new()));
  await Capture("Financial.AuthorityPreparation",async()=>await financial.PrepareFinancialAuthorityAsync(scope,new(true)));
  // These two normal APIs deliberately preserve their caller's genuine typed
  // command subject, exactly as FinancialCaseSetupOwner.Configure/Post authors it.
  await Capture("Financial.Configure",async()=>await financial.ConfigureAsync(new(){EntityId=new(p),Subject=new(ActorType.Command,ConfigureLedgerCommand.Actor,ConfigureLedgerCommand.Verb,p.ToString())}));
  await Capture("Financial.PostOpening",async()=>await financial.PostAsync(new(){EntityId=new(p),Subject=new(ActorType.Command,PostFundTransactionCommand.Actor,PostFundTransactionCommand.Verb,p.ToString())}));
  var assignment=EsDailyParameterScopeModel.Create("IFM-BACKTEST-ESDAILY-QUALIFICATION",f,p);
  await Capture("Parameters.State",async()=>await parameters.StateAsync(id));
  await Capture("Parameters.Version",async()=>await parameters.VersionAsync(new(id,1,"NoIO",new('a',64))));
  await Capture("Parameters.Assignment",async()=>await parameters.AssignmentAsync(assignment));
  await Capture("Parameters.AssignedBundle",async()=>await parameters.AssignedEsDailyBundleAsync(assignment));
  var references=new ReferenceQueryApi(producer);
  await Capture("Reference.Catalog",async()=>await references.QueryStrategyCatalogAsync(new(CatalogQueryOperation.Exact,Key:new(StrategyCatalogKind.Deployment,id,1))));
  await Capture("Reference.Lookup",async()=>await references.GetLookupDefinitionsAsync("AssetTypes"));
  await Capture("Reference.Symbols",async()=>await references.GetTradeStrategySymbolsAsync(TradeStrategyFamilyType.Futures));
  var service=DispatchProxy.Create<IActorService,RecordingProducer>();var serviceRecorder=(RecordingProducer)(object)service;
  serviceRecorder.Step="FuturesChange.ActualReferenceLookupService";serviceRecorder.Vectors=recorder.Vectors;
  using(var lookup=new ReferenceLookupActorService(service))
  {
   var before=recorder.Vectors.Count;
   try{await lookup.EnsureLoadedAsync();}catch(StopBeforeTransport){}
   if(recorder.Vectors.Count!=before+1||serviceRecorder.SentinelThrows!=1)throw new InvalidDataException("ACTUAL_LOOKUP_SERVICE_STOP_REQUIRED");
  }
  return recorder.Vectors.ToArray();
 }
}
public sealed class FinancialActualStartupApiVectorTests
{
 [Fact] public async Task Real_clients_stop_before_transport_and_preserve_canonical_request_kinds()
 {
  var vectors=await FinancialActualStartupApiVectors.CaptureAsync();Assert.Equal(24,vectors.Length);
  Assert.All(vectors,v=>Assert.DoesNotContain("Event.",v.Subject,StringComparison.Ordinal));
  Assert.StartsWith("Function.FinancialAuthorityPreparationFunction.",vectors.Single(v=>v.Step=="Financial.AuthorityPreparation").Subject);
  Assert.All(vectors.Where(v=>v.Step.StartsWith("Parameters.",StringComparison.Ordinal)),v=>Assert.StartsWith("Query.",v.Subject));
  Assert.All(vectors.Where(v=>v.Step.StartsWith("Reference.",StringComparison.Ordinal)&&v.Step!="Reference.LookupTypes"),v=>Assert.StartsWith("Query.ReferenceQuery.",v.Subject));
  Assert.StartsWith("Query.LookupTypeQuery.GetLookupTypes.",vectors.Single(v=>v.Step=="FuturesChange.ActualReferenceLookupService").Subject);
 }
}
