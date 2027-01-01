using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Strategy.StrategyCatalog;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Exports actual published workflow policy values on the preparation path; never calls default authoring or financial admission.</summary>
public static class EsDailySnapshotWorkflowConfiguration
{
 static readonly Lazy<string> ComposerIdentity=new(()=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer).Assembly.Location))));
 static readonly Lazy<string> CohortIdentity=new(()=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(EsDailyCompletedCohortPolicy).Assembly.Location))));
 public static Task<ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>> ResolveAsync(
  IServiceProvider services,AssignedEsDailyPublicationBundle bundle,EsDailyResolvedConfiguration basis,DateOnly date,DateTime now,CancellationToken token,EsDailyBoundFundingRecipe? funding=null)
  =>ResolveUntilAsync(services,bundle,basis,date,now,now.AddMinutes(1),token,funding);
 /// <summary>Explicit prepared-session expiry; normal resolver still intersects actual policy
 /// retirements. Ordinary Development callers retain the original one-minute request expiry.</summary>
 public static async Task<ImmutableDictionary<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>> ResolveUntilAsync(
  IServiceProvider services,AssignedEsDailyPublicationBundle bundle,EsDailyResolvedConfiguration basis,DateOnly date,DateTime now,
  DateTime preparationExpiryUtc,CancellationToken token,EsDailyBoundFundingRecipe? funding=null)
 {
  if(preparationExpiryUtc.Kind!=DateTimeKind.Utc||preparationExpiryUtc<=now)throw new ArgumentException("Explicit future UTC preparation expiry required.");
  var database=services.GetRequiredService<IConfigurationDbContext>();var deployments=services.GetRequiredService<IStrategyDeploymentReader>();
  var output=ImmutableDictionary.CreateBuilder<EsDailyStrategyCode,EsDailySnapshotAuxiliaryTarget>();
  foreach(var target in Enum.GetValues<EsDailyStrategyCode>()){
   var parameter=bundle.Children.Select(p=>p.Parameters).OfType<EsDailyStrategyParameterValue>().SingleOrDefault(p=>p.Value.Kind.ToString()==target.ToString())?.Value;
   if(parameter?.Workflow is not {} reference){output[target]=new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Missing("Exact strategy workflow publication is unavailable.")};continue;}
   try{
    var activation=await database.GetEffectiveTradeSelectionActivationAsync(reference.ActivationId,reference.ActivationVersion,reference.ActivationSha256,now,token).ConfigureAwait(false);
    if(!activation.DeploymentKeys.Contains(reference.Deployment))throw new InvalidOperationException("Exact deployment is absent from its assigned activation.");
    activation=activation with{DeploymentKeys=[reference.Deployment]};
    var preparationId=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("SnapshotConfigurationPreparation.v1/"+reference.ActivationSha256+"/"+target)).AsSpan(0,16));
    var binding=await new StrategySelectionUniverseResolver(database,deployments).ResolveAsync(activation,preparationId,1,preparationId,now,preparationExpiryUtc,date,token).ConfigureAwait(false);
    var portfolio=bundle.Root!.Reference;
    var portfolioParameters=(bundle.Root.Parameters as EsDailyPortfolioParameterValue)?.Value??throw new InvalidOperationException("Exact portfolio publication is absent.");
    var market=await EsDailyMarketPermission.ResolveAsync(database,new(portfolio.SetId,portfolio.Version,portfolio.ComponentCode,portfolio.PayloadSha256),EsDailyPolicyIds.For(parameter.Kind),now,token).ConfigureAwait(false);
    output[target]=ProjectResolved(basis,parameter,binding,market,portfolioParameters,portfolio.PayloadSha256,bundle.Assignment!.Revision,bundle.Assignment.Scope.ToString()!,date,
     services.GetRequiredService<TomasAI.IFM.Application.MarketData.Pricing.PricingSourceClockPolicy>().MaximumLeadMilliseconds,services.GetRequiredService<EsDailyCanonicalLimits>(),funding,token);
   }
   catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
   catch(Exception error){output[target]=new(){Configuration=EsDailyField<EsDailyResolvedConfiguration>.Missing(error.Message)};}
  }
  return output.ToImmutable();
 }
 /// <summary>Pure projection of explicitly resolved policy data. Performs no publication lookup, market read, or financial admission.</summary>
 public static EsDailySnapshotAuxiliaryTarget ProjectResolved(EsDailyResolvedConfiguration basis,EsDailyStrategyParameterSet parameter,
  TradeSelectionBinding binding,MarketConditionAssessmentBinding market,EsDailyPortfolioParameterSet portfolioParameters,string portfolioPayloadSha256,
  long assignmentRevision,string assignmentScope,DateOnly date,long maximumSourceClockLeadMilliseconds,EsDailyCanonicalLimits limits,
  EsDailyBoundFundingRecipe? funding=null,CancellationToken token=default)
 {
  var target=Enum.Parse<EsDailyStrategyCode>(parameter.Kind.ToString());
  var reference=parameter.Workflow??throw new InvalidOperationException("Exact strategy workflow reference is unavailable.");
    var rule=TradeSelectionContracts.CommonPolicy(binding).VariantRules.Single(r=>r.EsDailyPolicy==EsDailyPolicyIds.For(parameter.Kind));
    var candidate=binding.Candidates.Single();var variant=binding.CatalogDefinitions.Single(v=>v.Key==candidate.VariantKey);
    var structure=binding.CatalogDefinitions.Single(v=>v.Key==candidate.StructureKey);
    var compositionNode=candidate.SpecializedParameterBindings.Single(p=>p.Role==CompositionRulesContract.Role).ParameterSet;
    var rules=CompositionRulesContract.Read(binding.CatalogDefinitions.Single(n=>n.Key==compositionNode).SettingsJson);
    var compositionRule=rules.VariantRules.Single(r=>r.VariantKey==candidate.VariantKey);
    if(compositionRule.AdjustmentRules.Length!=0)throw new InvalidOperationException("Feature-dependent composition rules require an immutable resolved feature binding; base fallback is forbidden.");
    var composition=CompositionParameterResolver.Resolve(compositionRule,ImmutableDictionary<CompositionFeature,decimal>.Empty,token).Values;
    var riskRow=binding.PipelinePolicies.Single(p=>p.Kind==CatalogPipelineParameterKind.RiskManagement);
    var risk=RiskParameterSet.Read(riskRow.PayloadJson);
    var construction=SelectionConstructionPolicy.Read(TradeSelectionContracts.Policy(binding,candidate.CompositionPolicyReference).PayloadJson);
    using var variantJson=System.Text.Json.JsonDocument.Parse(variant.SettingsJson);
    var variantTolerance=variantJson.RootElement.GetProperty("BalanceTolerance").GetDecimal();
    if(compositionRule.BaseParameters.TargetNetDelta!=variantJson.RootElement.GetProperty("TargetNetDelta").GetDecimal()
     ||compositionRule.BaseParameters.BalanceTolerance>variantTolerance||compositionRule.BaseParameters.BalanceTolerance>construction.MaximumDeltaTolerance
     ||(variantJson.RootElement.GetProperty("SymmetricWings").GetBoolean()&&!compositionRule.RequireSymmetricWings)
     ||structure.Legs.Length>construction.MaximumLegs)throw new InvalidOperationException("Actual composition base/catalog/outer constraints do not agree.");
    var p=market.Parameters;
    if(!StringComparer.Ordinal.Equals(DailyFuturesGatePolicy.Version,"DailyFuturesGate.v3"))throw new NotSupportedException("The actual normal market selector version is not supported by this snapshot export.");
    EsDailyField<EsDailyNumber> Age(string name)=>p.Sources.SingleOrDefault(s=>s.SourceId==name) is {} source?Integer(source.MaximumAgeSeconds,"seconds"):new();
    var publishedGraphIdentity=reference.ActivationSha256+"/"+string.Join("/",binding.CatalogDefinitions.OrderBy(d=>TradeSelectionContracts.KeyText(d.Key),StringComparer.Ordinal).Select(d=>d.ContentHash))+"/"+string.Join("/",binding.PipelinePolicies.OrderBy(d=>d.Kind).ThenBy(d=>d.Id).ThenBy(d=>d.Version).Select(d=>d.Kind+":"+d.Id+":"+d.Version+":"+d.PayloadSha256));
    var configured=basis with{
     EffectiveStartNs=Integer(checked((binding.FrozenAtUtc.Ticks-DateTime.UnixEpoch.Ticks)*100),"nanoseconds"),EffectiveEndNs=Integer(checked((binding.ValidUntilUtc.Ticks-DateTime.UnixEpoch.Ticks)*100),"nanoseconds"),
     ContentSha256=Text(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(basis.ContentSha256.Value+"/"+publishedGraphIdentity+"/"+market.PayloadSha256+"/"+riskRow.PayloadSha256+"/"+ComposerIdentity.Value+"/"+CohortIdentity.Value+"/"+(funding?.ContentSha256??"FundingRecipeMissing"))))),PolicyId=Text(EsDailyPolicyIds.For(parameter.Kind)),SignalMaximumAge=Integer(p.TriggerMaximumAgeSeconds,"seconds"),QuoteMaximumAge=Age("ReferenceQuote"),LastTradeMaximumAge=Age("LastTrade"),FeedStatusMaximumAge=Age("FeedHealth"),FutureClockSkew=Integer(p.FutureClockSkewSeconds,"seconds"),CalendarCoveragePolicy=Text(p.CalendarCoveragePolicy),CompletedCohortPolicy=Text(EsDailyCompletedCohortPolicy.Version),CoverageLimits=Scalars(("CompletedCohortIntervalNs",Integer(EsDailyCompletedCohortPolicy.IntervalNs,"nanoseconds")),("CompletedCohortBoundaryAllowanceNs",Integer(EsDailyCompletedCohortPolicy.BoundaryAllowanceNs,"nanoseconds")),("EventRiskCalendarMaximumAgeSeconds",Age("EventRiskCalendar")),("SessionCalendarMaximumAgeSeconds",Age("SessionCalendar")),("CalendarDownloadMaximumAgeSeconds",Integer(p.CalendarDownloadMaximumAgeSeconds,"seconds")),("HighImpactBeforeMinutes",Integer(p.HighImpactBeforeMinutes,"minutes")),("HighImpactAfterMinutes",Integer(p.HighImpactAfterMinutes,"minutes")),("RateDecisionBeforeMinutes",Integer(p.RateDecisionBeforeMinutes,"minutes")),("RateDecisionAfterMinutes",Integer(p.RateDecisionAfterMinutes,"minutes")),("MarketCalculationPolicyVersion",Integer(3,"version")),("MarketResultLifetimeSeconds",Integer(p.HorizonProfile.ResultLifetimeSeconds,"seconds"))),
     CostPolicy=Text(TradeSelectionContracts.KeyText(compositionNode)),PricingPolicy=Text(TradeSelectionContracts.KeyText(compositionNode)),RoundingPolicy=Text(EsDailyCompositionRoundingPolicy.Version),RoundingSettings=Scalars(("MidpointToNaturalFraction",Decimal(composition.MidpointToNaturalFraction,"fraction")),("MaximumAdverseMoveTicks",Integer(composition.MaximumAdverseMoveTicks,"ticks"))),ConstructionPolicy=Text(candidate.CompositionPolicyReference.ToString()),RiskPolicy=Text(riskRow.PayloadSha256),
     MinimumMarginPerContract=Decimal(risk.MarginPerGrossContract,"USD"),MaximumQuantity=Integer(risk.MaximumUnits,"contracts"),RiskLimit=Decimal(risk.PerTradeRiskFraction,"fraction"),
     CostSettings=Scalars(("FeePerContract",Decimal(composition.FeePerContract,"USD")),("SlippageTicksPerLeg",Decimal(composition.SlippageTicksPerLeg,"ticks")),("RiskFeePerGrossContract",Decimal(risk.FeePerGrossContract,"USD"))),
     PricingSettings=Scalars(("MidpointToNaturalFraction",Decimal(composition.MidpointToNaturalFraction,"fraction")),("MaximumAdverseMoveTicks",Integer(composition.MaximumAdverseMoveTicks,"ticks"))),
     RiskSettings=Scalars(("PerTradeRiskFraction",Decimal(risk.PerTradeRiskFraction,"fraction")),("IncrementalLossReserve",Decimal(risk.IncrementalLossReserve,"USD")),("FuturesRoundTripCommissionUsd",risk.FuturesRoundTripCommissionUsd is {} commission?Decimal(commission,"USD"):EsDailyField<EsDailyNumber>.Missing("Published risk policy does not declare futures round-trip commission.")),("FuturesExecutionAllowanceTicks",risk.FuturesExecutionAllowanceTicks is {} allowance?Integer(allowance,"ticks"):EsDailyField<EsDailyNumber>.Missing("Published risk policy does not declare futures execution allowance."))),
     FundingSettings=Scalars(("MarginPerGrossContract",Decimal(risk.MarginPerGrossContract,"USD")),("VariationReservePerGrossContract",Decimal(risk.VariationReservePerGrossContract,"USD"))),
     QuantitySettings=Scalars(("MaximumContracts",Integer(risk.MaximumUnits,"contracts"))),ConstructionSettings=Scalars(("MaximumLegs",Integer(construction.MaximumLegs,"legs")),("MaximumDeltaTolerance",Decimal(construction.MaximumDeltaTolerance,"underlying-equivalent")),("VariantBalanceTolerance",Decimal(variantTolerance,"underlying-equivalent")),("MaximumComboSpreadTicks",Decimal(composition.MaximumComboSpreadTicks,"ticks")),("MaximumUnderlyingSpreadTicks",Decimal(composition.MaximumUnderlyingSpreadTicks,"ticks")),("MinimumDisplayedSize",Decimal(composition.MinimumDisplayedSize,"contracts")),("ParticipationFraction",Decimal(composition.ParticipationFraction,"fraction")),("TargetNetDelta",Decimal(composition.TargetNetDelta,"underlying-equivalent")),("BalanceTolerance",Decimal(composition.BalanceTolerance,"underlying-equivalent")),("FuturesStressDistance",Decimal(composition.FuturesStressDistance,"points")),("CandidateLifetimeMilliseconds",Integer(composition.CandidateLifetimeMilliseconds,"milliseconds")),("CompositionAdjustmentRuleCount",Integer(compositionRule.AdjustmentRules.Length,"rules")),("CompositionEnforceAge",Integer(RiskLatency.EnforcesAgeLimit(risk.Environment)?1:0,"flag")),("MaximumQuoteAgeMilliseconds",Integer(composition.MaximumQuoteAgeMilliseconds,"milliseconds")),("MaximumQuoteSkewMilliseconds",Integer(composition.MaximumQuoteSkewMilliseconds,"milliseconds")),("MaximumSourceClockLeadMilliseconds",Integer(maximumSourceClockLeadMilliseconds,"milliseconds"))),
     GuardApplicability=Text(target==EsDailyStrategyCode.MorningBull?"Required":"NotRequired"),PressureApplicability=Text(target==EsDailyStrategyCode.MorningBear?"NotRequired":"Required")
    };
    configured=EsDailyCandidateFundingBinding.Apply(configured,funding);
    var metadata=ImmutableDictionary<string,EsDailyCanonicalValue>.Empty
     .Add("ES.Daily.CapturedWorkflowBindingValidity.v1",new EsDailyCanonicalValue.Map([
      KeyValuePair.Create<string,EsDailyCanonicalValue>("kind",new EsDailyCanonicalValue.String("BoundedResolvedWorkflowBinding")),
      KeyValuePair.Create<string,EsDailyCanonicalValue>("bindingSha256",new EsDailyCanonicalValue.String(binding.PayloadSha256)),
      KeyValuePair.Create<string,EsDailyCanonicalValue>("meaning",new EsDailyCanonicalValue.String("Actual normal resolver FrozenAt/ValidUntil; preparation request expiry intersected with exact policy retirements, not a claim of root publication retirement."))]))
     .Add("ES.Daily.ResolvedRoundingPolicy.v1",new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("policyId",new EsDailyCanonicalValue.String(EsDailyCompositionRoundingPolicy.Version)),KeyValuePair.Create<string,EsDailyCanonicalValue>("implementationSha256",new EsDailyCanonicalValue.String(ComposerIdentity.Value)),KeyValuePair.Create<string,EsDailyCanonicalValue>("rule",new EsDailyCanonicalValue.String("Floor raw signed debit with its tick; recalculate tick at first limit; floor again."))]))
     .Add("ES.Daily.ResolvedCohortPolicy.v1",new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("policyId",new EsDailyCanonicalValue.String(EsDailyCompletedCohortPolicy.Version)),KeyValuePair.Create<string,EsDailyCanonicalValue>("implementationSha256",new EsDailyCanonicalValue.String(CohortIdentity.Value))]));
    metadata=metadata.Add("ES.Daily.ResolvedMarketCalculationPolicy.v1",new EsDailyCanonicalValue.Map([
     KeyValuePair.Create<string,EsDailyCanonicalValue>("provenanceKind",new EsDailyCanonicalValue.String("CodeOwned")),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("policyId",new EsDailyCanonicalValue.String(DailyFuturesGatePolicy.Version)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("implementationSha256",new EsDailyCanonicalValue.String(ComposerIdentity.Value)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("implementationMvid",new EsDailyCanonicalValue.String(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.MarketCondition.Model.DailyFuturesGateCalculator).Assembly.ManifestModule.ModuleVersionId.ToString("D"))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("sourceMethod",new EsDailyCanonicalValue.String("TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Realtime.Actor.IntrinsicTimeStrategyWorkflowRealtimeActor.CreateAssessmentExecute")),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("appliesTo",new EsDailyCanonicalValue.String("ES/Daily/Futures/EMA-stack branch after actual Regime eligibility")),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("publishedParameterHash",new EsDailyCanonicalValue.String(market.PayloadSha256)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("publishedModeVersion",new EsDailyCanonicalValue.Integer(market.ModeVersion.ToString(CultureInfo.InvariantCulture)))]))
     .Add("ES.Daily.ResolvedRiskPolicy.v1",new EsDailyCanonicalValue.Map([
     KeyValuePair.Create<string,EsDailyCanonicalValue>("payloadJson",new EsDailyCanonicalValue.String(riskRow.PayloadJson)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("parameterSetId",new EsDailyCanonicalValue.String(risk.ParameterSetId.ToString("D"))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("schemaVersion",new EsDailyCanonicalValue.Integer(risk.SchemaVersion.ToString(CultureInfo.InvariantCulture))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("version",new EsDailyCanonicalValue.Integer(risk.Version.ToString(CultureInfo.InvariantCulture))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("payloadSha256",new EsDailyCanonicalValue.String(riskRow.PayloadSha256)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("environment",new EsDailyCanonicalValue.String(risk.Environment)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("futuresLossBasis",risk.FuturesLossBasis is null?new EsDailyCanonicalValue.Null():new EsDailyCanonicalValue.String(risk.FuturesLossBasis))]));
    metadata=metadata.Add("ES.Daily.ResolvedPortfolioParameters.v1",new EsDailyCanonicalValue.Map([
     KeyValuePair.Create<string,EsDailyCanonicalValue>("portfolioId",new EsDailyCanonicalValue.Integer(portfolioParameters.PortfolioId.ToString(CultureInfo.InvariantCulture))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("fundId",new EsDailyCanonicalValue.Integer(portfolioParameters.FundId.ToString(CultureInfo.InvariantCulture))),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("accountAlias",new EsDailyCanonicalValue.String(portfolioParameters.AccountAlias)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("payloadSha256",new EsDailyCanonicalValue.String(portfolioPayloadSha256)),
     KeyValuePair.Create<string,EsDailyCanonicalValue>("payloadJson",new EsDailyCanonicalValue.String(System.Text.Json.JsonSerializer.Serialize(portfolioParameters,EsDailySnapshotJson.CreateOptions())))]));
    metadata=metadata.Add("ES.Daily.ResolvedProduct.v1",new EsDailyCanonicalValue.Map([KeyValuePair.Create<string,EsDailyCanonicalValue>("symbol",new EsDailyCanonicalValue.String(candidate.Product.Symbol)),KeyValuePair.Create<string,EsDailyCanonicalValue>("exchange",new EsDailyCanonicalValue.String(candidate.Product.Exchange)),KeyValuePair.Create<string,EsDailyCanonicalValue>("currency",new EsDailyCanonicalValue.String(candidate.Product.Currency))]));
    metadata=metadata.Add(TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition.EsDailyProtectionConstructionRecipeCodec.ExtensionKey,EsDailySnapshotProtectionPublication.Create(target,configured.PolicyId.Value!,configured.ConstructionPolicy.Value!,candidate.CompositionPolicyReference.PayloadSha256,configured.ContentSha256.Value!,parameter.MorningBear?.TrailingDrawdownUsd,limits));
    if(funding is not null)metadata=metadata.Add(EsDailyFundingRecipeContract.ExtensionKey,EsDailyFundingRecipeContract.Metadata(funding));
    var catalog=new EsDailyCatalogAssignment{StrategyId=Text(TradeSelectionContracts.KeyText(candidate.StrategyKey)),DeploymentId=Text(TradeSelectionContracts.KeyText(candidate.DeploymentKey)),VariantId=Text(TradeSelectionContracts.KeyText(candidate.VariantKey)),ProductId=Text(candidate.Product.ProductId.ToString(CultureInfo.InvariantCulture)),CapabilitySha256=Text(structure.ContentHash),CapabilityVersion=Text(rule.BuilderCapabilityVersion.ToString(CultureInfo.InvariantCulture)),PermittedWaveRegime=Text(rule.AllowedRegimeDirections.Single().ToString()),PermittedOrderBias=Text(variant.Bias),AssignmentRevision=Integer(assignmentRevision,"revision"),AssignmentScope=Text(assignmentScope),MaximumQuantity=Integer(risk.MaximumUnits,"contracts"),EsPermitted=EsDailyField<EsDailyFlag>.Present(new(candidate.Product.Symbol=="ES")),FuturesPermitted=EsDailyField<EsDailyFlag>.Present(new(structure.Capabilities.Any(c=>c.Role=="builder"&&c.Code=="Future")))};
    var windows=Windows(target,date,parameter.EntryWindows);
    return new(){Extensions=metadata,InstrumentSession=EsDailyField<EsDailyInstrumentSession>.Present(new(){Windows=EsDailyField<EsDailyWindowRoster>.Present(windows)}),Configuration=EsDailyField<EsDailyResolvedConfiguration>.Present(configured),Catalog=EsDailyField<EsDailyCatalogAssignment>.Present(catalog)};
 }
 public static EsDailyWindowRoster Windows(EsDailyStrategyCode target,DateOnly date,IReadOnlyList<TomasAI.IFM.Domain.Reference.Shared.ParameterSets.EsDailyWindow> declared)
 {
  var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
  long At(int minute)=>checked((TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue).AddMinutes(minute),eastern).Ticks-DateTime.UnixEpoch.Ticks)*100);
  return new(){Items=declared.Select((w,i)=>new TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.EsDailyWindow{WindowId=Text(target+"."+i.ToString(CultureInfo.InvariantCulture)),StartNs=Integer(At(w.StartMinute),"nanoseconds"),EndNs=Integer(At(w.EndMinute),"nanoseconds")}).ToImmutableArray()};
 }
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Integer(long value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"ExactPublishedWorkflowPolicy.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyNumber> Decimal(decimal value,string unit)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Decimal,unit,"ExactPublishedWorkflowPolicy.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
 static EsDailyField<EsDailyPolicyScalars> Scalars(params (string Name,EsDailyField<EsDailyNumber> Value)[] values)=>EsDailyField<EsDailyPolicyScalars>.Present(new(){Items=values.Select(v=>new EsDailyPolicyScalar(v.Name,v.Value)).ToImmutableArray()});
}
