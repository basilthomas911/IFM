using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Preparation;
using TomasAI.IFM.Application.Storage;
using System.Collections.Immutable;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Backtesting.Worker.Trading;
public sealed partial class BacktestingPreparedRamNormalGraphCreator
{
 async Task<IReadOnlyList<EsDailySnapshotAuxiliaryPublication>> RuntimeConfigurationsAsync(Allocation s,
  AssignedEsDailyPublicationBundle bundle,EsDailyFinancialPublicationRequest request,IReadOnlyList<BacktestingPreparedStrategyTemplate> templates,BacktestingPreparedSourceClassification classification,CancellationToken token,bool publish=true)
 {
  var root=bundle.Root!;var ns=checked((s.Clock!.GetUtcNow().UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100);
  static EsDailyField<string> Text(string x)=>EsDailyField<string>.Present(x);
  static EsDailyField<EsDailyNumber> Number(long x,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,
   "ActualPreparedFinancialConfiguration.v1",ExactText:x.ToString(System.Globalization.CultureInfo.InvariantCulture)));
  var receipt=new EsDailySourceReceipt{SourceId=Text(root.Reference.SetId.ToString("D")),SourceVersion=Text(root.Reference.Version.ToString()),
   PayloadSha256=Text(root.Reference.PayloadSha256),ClockDomain=Text("UTC"),AvailableNs=Number(ns,"nanoseconds")};
  var config=new EsDailyResolvedConfiguration{BundleId=Text(root.Reference.SetId.ToString("D")),PolicyVersion=Text(root.Reference.Version.ToString()),
   ContentSha256=Text(root.Reference.PayloadSha256),Enabled=EsDailyField<EsDailyFlag>.Present(new(bundle.Assignment!.Enabled&&
    root.Parameters is EsDailyPortfolioParameterValue{Value.Enabled:true})),MaximumQuantity=Number(((EsDailyPortfolioParameterValue)root.Parameters!).Value.MaximumContracts,"contracts"),
   PublicationReceipt=EsDailyField<EsDailySourceReceipt>.Present(receipt)};
  var targets=await EsDailySnapshotWorkflowConfiguration.ResolveUntilAsync(s.Graph!.Services,bundle,config,request.Session,
   s.Clock.GetUtcNow().UtcDateTime,s.Request!.Activation.FlattenUtc,token,input.Funding).ConfigureAwait(false);
  var definition=await QualifiedFutureDefinitionAsync(s,request.Contract,classification,token).ConfigureAwait(false);
  targets=targets.ToImmutableDictionary(target=>target.Key,target=>
   BacktestingPreparedReferenceConfiguration.Apply(classification,templates.Single(template=>template.Strategy==target.Key.ToString()),request.Contract,
    EsDailySnapshotFutureDefinitionProjection.Apply(target.Value,request.Contract,definition,ns)));
  var limits=s.Get<EsDailyCanonicalLimits>();
  targets=targets.ToImmutableDictionary(target=>target.Key,target=>BacktestingPreparedSelectedExitConfiguration.Apply(
   templates.Single(template=>template.Strategy==target.Key.ToString()),target.Value,preparedFillAtrConfigured:false,limits));
  if(targets.Count!=4||targets.Values.Any(t=>t.Configuration?.Status!=EsDailyFieldStatus.Present)){
   var missing=string.Join(" | ",Enum.GetValues<EsDailyStrategyCode>().Where(code=>!targets.TryGetValue(code,out var target)||target.Configuration?.Status!=EsDailyFieldStatus.Present)
    .Select(code=>targets.TryGetValue(code,out var target)?code+": "+(target.Configuration?.Reason??"Configuration field absent"):code+": Target absent"));
   throw new InvalidOperationException("BACKTEST.FINANCIAL.ACTUAL_WORKFLOW_CONFIGURATION_UNAVAILABLE: Count="+targets.Count+"; "+missing);
  }
  foreach(var target in targets){if(classification==BacktestingPreparedSourceClassification.IndependentHistoricalDerivation)BacktestingPreparedFutureDefinition.RequireFinal(target.Value,request.Contract);BacktestingPreparedFutureDefinition.RequireSelectedExit(templates.Single(template=>template.Strategy==target.Key.ToString()),target.Value,limits);}
  if(publish)s.Get<EsDailySnapshotPreparationMemory>().Publish(new(request.Contract,request.Session,root.Reference.PayloadSha256,ns,
   EsDailyField<EsDailyResolvedConfiguration>.Present(config),null,"ActualPreparedFinancialConfiguration",WorkflowTargets:targets));
  return[new(request.Namespace,request.Scope,request.Contract,request.Session.ToString("yyyy-MM-dd"),
   "ActualConfiguration/"+root.Reference.PayloadSha256,ns,ns,targets.ToImmutableDictionary(p=>p.Key,p=>new EsDailySnapshotAuxiliaryTarget{
    Configuration=p.Value.Configuration,Catalog=p.Value.Catalog,Extensions=p.Value.Extensions}))];
 }
 async Task<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.FuturesContractV3ReadModel> QualifiedFutureDefinitionAsync(Allocation s,string contract,BacktestingPreparedSourceClassification classification,CancellationToken token)
 {
  var cached=s.Application?.QualifiedFutureDefinition??s.QualifiedFutureDefinition;
  if(cached is not null){if(cached.ContractId!=contract||cached.DefinitionTimestampUtc>s.Clock!.GetUtcNow())throw new InvalidDataException("BACKTEST.FINANCIAL.CACHED_FUTURE_SCOPE_MISMATCH");return cached;}
  var retained=await s.Get<IDbContextFactory>().SecuritiesDb.GetFuturesContractAsync(contract,token).ConfigureAwait(false)
   ??throw new InvalidDataException("BACKTEST.FINANCIAL.ACTUAL_SELECTED_FUTURE_DEFINITION_REQUIRED");
  if(BacktestingPreparedFutureDefinition.IsQualified(retained,contract)||classification==BacktestingPreparedSourceClassification.SyntheticControlled){s.QualifiedFutureDefinition=retained;if(s.Application is not null)s.Application.QualifiedFutureDefinition=retained;return retained;}
  var store=s.Get<TomasAI.IFM.Application.MarketData.Contracts.IInstrumentDefinitionStore>();
  var snapshot=await store.GetSnapshotAsync(token).ConfigureAwait(false)??throw new InvalidDataException("BACKTEST.FINANCIAL.PUBLISHED_PROVIDER_REFERENCE_REQUIRED");
  string? cursor=null;var cursors=new HashSet<string>(StringComparer.Ordinal);var found=new List<TomasAI.IFM.Domain.MarketData.Shared.ViewModels.InstrumentDefinitionSelection>();var pages=0;
  do{
   if(++pages>32)throw new InvalidDataException("BACKTEST.FINANCIAL.BOUNDED_PROVIDER_REFERENCE_REQUIRED");
   var page=await store.GetSelectionPageAsync(new(){Dataset=retained.Dataset,Root=retained.Symbol,Options=false,SnapshotId=snapshot.Id,PageSize=200,Expiry=retained.LastTradeDate},s.Clock!.GetUtcNow(),token).ConfigureAwait(false);
   if(page.SnapshotId!=snapshot.Id)throw new InvalidDataException("BACKTEST.FINANCIAL.PROVIDER_SNAPSHOT_CHANGED");
   found.AddRange(page.Items.Where(p=>p.InstrumentId==retained.InstrumentId&&p.PublisherId==retained.PublisherId&&p.DefinitionDigest==retained.DefinitionDigest));
   cursor=page.ContinuationToken;if(cursor is not null&&!cursors.Add(cursor))throw new InvalidDataException("BACKTEST.FINANCIAL.PROVIDER_CURSOR_REPEATED");
  }while(cursor is not null);
  if(found.Count!=1)throw new InvalidDataException("BACKTEST.FINANCIAL.EXACT_PROVIDER_REFERENCE_UNAVAILABLE");
  var qualified=BacktestingPreparedFutureDefinition.Project(retained,found[0],s.Clock!.GetUtcNow());
  s.QualifiedFutureDefinition=qualified;if(s.Application is not null)s.Application.QualifiedFutureDefinition=qualified;
  return qualified;
 }
}
