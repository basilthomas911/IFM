using System.Collections.Immutable;
using System.Globalization;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotRead;
using static TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.EsDailySnapshotMarketPolicy;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

/// <summary>Snapshot-only assessment. No grants, reservations, latest financial reads or broker calls.</summary>
public sealed class EsDailySnapshotRiskPolicy(EsDailyCanonicalLimits limits):IEsDailySnapshotRiskPolicy
{
 public EsDailyStageAssessment Assess(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult composition)=>AssessCore(snapshot,composition,null);
 internal EsDailyStageAssessment AssessCore(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult? composition,EsDailyRuntimeBusinessContext? runtime)
 {
  decimal Exact(EsDailyField<EsDailyNumber> f,string path,bool config=false)=>runtime is null?EsDailySnapshotRead.Exact(f,path,config):runtime.Exact(f,path,config);
  long Integer(EsDailyField<EsDailyNumber> f,string path,bool config=false)=>runtime is null?EsDailySnapshotRead.Integer(f,path,config):runtime.Integer(f,path,config);
  EsDailyField<EsDailyNumber> Scalar(EsDailyField<EsDailyPolicyScalars> f,string name)=>runtime is null?EsDailySnapshotRead.Scalar(f,name):runtime.Policies.Scalar(f,name);

  var checks=ImmutableArray.CreateBuilder<EsDailyCheck>();
  static string Amount(decimal value)=>value.ToString("0.############################",CultureInfo.InvariantCulture);
  static string Time(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100).ToString("yyyy-MM-dd HH:mm:ss.fffffff 'UTC'",CultureInfo.InvariantCulture);
  void Check(string code,string text,EsDailyCanonicalValue actual,EsDailyCanonicalValue required)=>checks.Add(new(code,"Performed",text,actual,required,[]));
  EsDailyStageAssessment Result(EsDailyBusinessDecision d,string code,string text,string? missing=null)=>new(d,code,text,checks.ToImmutable(),missing);
  try{
   EsDailyComposedSnapshotCandidate? wireCandidate=null;EsDailyCandidateValues candidate;
   if(runtime is null){
    if(composition!.Identity!=snapshot.Identity||composition.SnapshotHash!=snapshot.SnapshotHash)throw new Unavailable("Composition.ActualSnapshotIdentity");
    try{wireCandidate=EsDailyComposedCandidateCodec.Read(composition);candidate=EsDailyCandidateValues.FromWire(wireCandidate);}catch(Exception e)when(e is InvalidDataException or InvalidOperationException or KeyNotFoundException){throw new Unavailable("Composition.ActualComposedEvidence");}
   }else{
    if(runtime.Composition is not{} actual||!ReferenceEquals(actual.Snapshot,runtime.Snapshot)||actual.Payload is not EsDailyRuntimeCandidate typed||!ReferenceEquals(typed.Snapshot,runtime.Snapshot))throw new Unavailable("Composition.ActualSnapshotIdentity");
    runtime.Candidate=typed;candidate=typed.Values;
   }
   var config=Need(snapshot.Configuration,"Configuration",true);var instrument=Need(snapshot.InstrumentSession,"InstrumentSession");var catalog=Need(snapshot.Catalog,"Catalog",true);
   var cut=Need(snapshot.ObservationCut,"ObservationCut");var at=Integer(cut.KnowledgeCutNs,"KnowledgeCutNs");
   var contract=Need(instrument.Contract,"InstrumentSession.Contract");var configHash=Need(config.ContentSha256,"Configuration.ContentSha256",true);
   if(candidate.Contract!=contract||candidate.ConfigurationHash!=configHash||candidate.MaximumUnits!=1||candidate.Multiplier!=50||candidate.Tick!=.25m||candidate.BrokerLegLimitPrice<=0||candidate.Notional!=Math.Abs(candidate.SignedLimit)*50m)throw new Unavailable("Composition.ExactOneContractEsIdentity");
   if(candidate.ValidUntilNs<=at)return Result(EsDailyBusinessDecision.NotEligible,"RM.CANDIDATE_EXPIRED",$"No Trade. The composed {candidate.Contract} order expired at {Time(candidate.ValidUntilNs)}; this evaluation is at {Time(at)}, and order validity must extend beyond that time.");
   if(!snapshot.Extensions.TryGetValue("ES.Daily.ResolvedRiskPolicy.v1",out var policyNode)||policyNode is not EsDailyCanonicalValue.Map policyMap)throw new Unavailable("Configuration.ExactPublishedRiskPolicy",true);
   var policyFields=runtime is null?policyMap.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal):runtime.Policies.Map(policyMap);
   string Text(Dictionary<string,EsDailyCanonicalValue> fields,string name)=>fields.TryGetValue(name,out var v)&&v is EsDailyCanonicalValue.String s?s.Value:throw new Unavailable("Configuration."+name,true);
   RiskParameterSet policy;try{policy=runtime is null?RiskParameterSet.Read(Text(policyFields,"payloadJson")):runtime.Policies.Risk(runtime.Snapshot.Strategy);}catch(ArgumentException){throw new Unavailable("Configuration.PublishedRiskPolicyPayload",true);}
   var policyHash=runtime is null?policy.Hash():runtime.Policies.For(runtime.Snapshot.Strategy).RiskHash;
   if(policyHash!=Text(policyFields,"payloadSha256")||policyHash!=Need(config.RiskPolicy,"Configuration.RiskPolicy",true)||policy.Environment!=Text(policyFields,"environment")||policy.SchemaVersion!=2||policy.MaximumUnits!=1)throw new Unavailable("Configuration.ExactPublishedRiskPolicyIdentity",true);
   if(Exact(config.MaximumQuantity,"Configuration.MaximumQuantity",true)!=1||Exact(catalog.MaximumQuantity,"Catalog.MaximumQuantity",true)!=1)throw new Unavailable("Configuration.ExactOneContractQuantity",true);
   if(!snapshot.Extensions.TryGetValue(EsDailyFundingRecipeContract.ExtensionKey,out var fundingNode)||fundingNode is not EsDailyCanonicalValue.Map fundingMap)throw new Unavailable("Configuration.ExplicitFundingRecipe",true);
   var fundingFields=runtime is null?fundingMap.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal):runtime.Policies.Map(fundingMap);
   var recipeId=Text(fundingFields,"recipeId");var recipeHash=Text(fundingFields,"contentSha256");
   if(recipeId is not (EsDailyFundingRecipeContract.PolicyId or EsDailyFundingRecipeContract.StoneXPolicyId)||fundingFields["version"] is not EsDailyCanonicalValue.Integer{Value:"1"}||Text(fundingFields,"status")!="Candidate"||recipeHash.Length!=64||fundingFields["suppliesTradingAuthority"] is not EsDailyCanonicalValue.Boolean{Value:false})throw new Unavailable("Configuration.FundingRecipeIdentity",true);
   if(string.IsNullOrWhiteSpace(Text(fundingFields,"publicationReference"))||string.IsNullOrWhiteSpace(Text(fundingFields,"provenance"))||Text(fundingFields,"specificationSha256").Length!=64||Text(fundingFields,"sourceFileSha256").Length!=64)throw new Unavailable("Configuration.FundingRecipeProvenance",true);
   long FundingTime(string name)=>fundingFields[name] is EsDailyCanonicalValue.Integer i?long.Parse(i.Value,CultureInfo.InvariantCulture):throw new Unavailable("Configuration.FundingRecipe."+name,true);
   if(at<FundingTime("effectiveFromNs")||(fundingFields["effectiveUntilNs"] is not EsDailyCanonicalValue.Null&&at>=FundingTime("effectiveUntilNs")))throw new Unavailable("Configuration.FundingRecipeEffectivity",true);
   var minimum=Exact(config.MinimumMarginPerContract,"Configuration.MinimumMarginPerContract",true);var capital=Exact(config.RequiredCapitalPerContract,"Configuration.RequiredCapitalPerContract",true);
   var stoneX=recipeId==EsDailyFundingRecipeContract.StoneXPolicyId;
   if(minimum!=(stoneX?1450m:25000m)||capital!=(stoneX?EsDailyFundingRecipeContract.StoneXRequiredCapital:50000m)||Need(config.FundingPolicy,"Configuration.FundingPolicy",true)!=recipeId)throw new Unavailable("Configuration.Explicit25000Margin50000CapitalRule",true);
   if(!snapshot.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var authorityNode))throw new Unavailable("Financial.CapturedRiskSizingAuthority");
   EsDailyCapturedRiskAuthority captured;
   try{if(runtime is null)captured=EsDailyCapturedRiskAuthorityCodec.Read(authorityNode);else{var prepared=runtime.Policies.For(runtime.Snapshot.Strategy);if(!ReferenceEquals(prepared.AuthoritySource,authorityNode))throw new InvalidDataException("Typed authority requires explicit preparation/capture.");if(prepared.AuthorityError is{} decodeError)throw decodeError;if(prepared.Authority is null)throw new InvalidDataException("Typed authority requires explicit preparation/capture.");captured=prepared.Authority;}}catch(Exception e)when(e is InvalidDataException or ArgumentException or FormatException or KeyNotFoundException){throw new Unavailable("Financial.CompleteTypedRiskSizingAuthority");}
   var authority=captured.Authority;
   if(!snapshot.Extensions.TryGetValue("ES.Daily.ResolvedProduct.v1",out var productNode)||productNode is not EsDailyCanonicalValue.Map productMap)throw new Unavailable("Configuration.ActualProductScope",true);
   var product=runtime is null?productMap.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal):runtime.Policies.Map(productMap);
   var underlying=FinancialScopeKeys.Underlying(Text(product,"symbol"),Text(product,"exchange"),Text(product,"currency"));
   if(!snapshot.Extensions.TryGetValue("ES.Daily.ResolvedPortfolioParameters.v1",out var scopeNode)||scopeNode is not EsDailyCanonicalValue.Map scopeMap)throw new Unavailable("Configuration.PublishedPortfolioScope",true);
   var scope=runtime is null?scopeMap.Entries.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal):runtime.Policies.Map(scopeMap);
   bool Id(string name,int actual)=>scope.TryGetValue(name,out var n)&&n is EsDailyCanonicalValue.Integer i&&i.Value==actual.ToString(CultureInfo.InvariantCulture);
   if(!Id("portfolioId",authority.PortfolioId)||!Id("fundId",authority.FundId)||Text(scope,"accountAlias")!=captured.AccountAlias)throw new Unavailable("Financial.PublishedPortfolioFundAccountScope");
   if(!captured.AllScopesCaptured||!EsDailyCapturedRiskAuthorityCodec.HasAllRequiredScopes(authority)||captured.Namespace!=(runtime?.Snapshot.Group.Trigger.Namespace??snapshot.Identity.Namespace)||captured.EvaluationScopeId!=(runtime?.Snapshot.Group.Trigger.EvaluationScopeId??snapshot.Identity.EvaluationScopeId)||captured.Contract!=contract||string.IsNullOrWhiteSpace(captured.AccountAlias)||authority.UnderlyingId!=underlying||authority.Environment!=policy.Environment||TradeSelectionContracts.KeyText(authority.DeploymentKey)!=Need(catalog.DeploymentId,"Catalog.DeploymentId",true)||EsDailyCapturedRiskAuthorityCodec.AvailableNs(captured)>at)throw new Unavailable("Financial.CapturedAuthorityScopeAndKnowledgeCut");
   var grossAuthority=authority.Limits.SingleOrDefault(l=>l.ScopeKind==CapacityScopeKind.Fund&&l.ScopeKey==FinancialScopeKeys.Fund(authority.FundId)&&l.Measure==CapacityMeasure.GrossContracts&&l.Unit==CapacityUnit.Contracts);
   if(grossAuthority is not{Enabled:true}||grossAuthority.Maximum<1||grossAuthority.Maximum>(stoneX?15:1))throw new Unavailable("Financial.ExactOneContractFundAuthority");
   var when=DateTime.UnixEpoch.AddTicks(at/100);var valid=DateTime.UnixEpoch.AddTicks(candidate.ValidUntilNs/100);
   if(authority.EvaluatedAtUtc>when||authority.ValidUntilUtc<=when)throw new Unavailable("Financial.CapturedAuthorityValidity");
   // Require the candidate funding allocation separately; preserve the actual published margin/fee/variation schedule.
   Check("RM.ALLOCATION_CAPITAL","Explicit candidate recipe sets buffered capital per contract; actual margin is quoted independently.",Map(("availableCash",D(authority.AvailableCash)),("riskCapital",D(authority.RiskCapital)),("actualMarginPerContract",D(policy.MarginPerGrossContract))),Map(("requiredCapitalPerContract",D(capital)),("minimumMarginPerContract",D(minimum))));
   if(authority.AvailableCash<capital||authority.RiskCapital<capital)return Result(EsDailyBusinessDecision.NotEligible,"RM.INSUFFICIENT_ALLOCATION_CAPITAL",$"No Trade. Cached available cash ${Amount(authority.AvailableCash)} and risk capital ${Amount(authority.RiskCapital)} must each cover ${Amount(capital)} for 1 {contract} contract under {recipeId}; {(authority.AvailableCash<capital?"available cash":"risk capital")} is insufficient.");
   if(policy.MarginPerGrossContract<minimum)return Result(EsDailyBusinessDecision.NotEligible,"RM.MARGIN_BELOW_REQUIRED_MINIMUM",$"No Trade. Published margin ${Amount(policy.MarginPerGrossContract)} per {contract} contract is below the selected funding rule's required minimum ${Amount(minimum)}.");
   if(!(runtime is null?EsDailySnapshotProtectionMath.Matches(snapshot,wireCandidate!):MatchesRuntimeProtection(snapshot,candidate,runtime)))throw new Unavailable("Composition.TargetSpecificFrozenProtection");
   var trail=candidate.TrailDistance;
   var market=Need(snapshot.Market,"Market");var mid=(Exact(market.Bid,"Market.Bid")+Exact(market.Ask,"Market.Ask"))/2m;
   ImmutableArray<RiskLegInput> legs=[new(contract,underlying,true,false,0,candidate.OrderDirection,50,mid,0,0,0,1,0,0,0)];
   var fee=Exact(Scalar(config.CostSettings,"FeePerContract"),"CostSettings.FeePerContract",true);
   var unit=EsDailyStopRiskModel.CalculateSnapshotStop(legs,candidate.SignedWorst,candidate.OneSideEstimatedCost,fee,policy.IncrementalLossReserve,candidate.PlannedLoss,candidate.StressLoss,policy.Sizing(),trail);
   // Assess at the captured strategy cut, narrowing validity only; original owner observation remains in the immutable source receipt.
   authority=authority with{EvaluatedAtUtc=when,ValidUntilUtc=authority.ValidUntilUtc<valid?authority.ValidUntilUtc:valid};
   ImmutableArray<RiskQuantityFunding> funding=[];RiskSizingResult? sizing=null;RuntimeRiskSizing? typedSizing=null;ImmutableArray<RuntimeRiskFunding> typedFunding=[];int sizingUnits;ImmutableArray<string> sizingReasons;
   RiskQuantityCheck? quantityEvidence=null;
   void ObserveQuantity(RiskQuantityCheck evidence)=>quantityEvidence=evidence;
   if(runtime is null){funding=EmulatorMarginModel.QuoteSnapshot(policy,EsDailyCanonical.Hash(EsDailyComposedCandidateCodec.Write(wireCandidate!),limits),1,captured.AccountAlias,policy.Environment,authority.EvaluatedAtUtc,authority.ValidUntilUtc);sizing=RiskSizingModel.Calculate(unit,policy.Sizing(),authority,1,funding,1m,inspect:ObserveQuantity);sizingUnits=sizing.StrategyUnits;sizingReasons=sizing.Reasons;}
   else{typedFunding=EmulatorMarginModel.QuoteNumbers(policy,1,captured.AccountAlias,policy.Environment,authority.EvaluatedAtUtc,authority.ValidUntilUtc);typedSizing=RiskSizingModel.CalculateNumbers(unit,policy.Sizing(),authority,1,typedFunding,1m,inspect:ObserveQuantity);sizingUnits=typedSizing.StrategyUnits;sizingReasons=typedSizing.Reasons;}
   Check("RM.STOP_LOSS_AND_CAPACITY","Same stop-risk, gross-margin and all portfolio/fund/deployment/underlying scope arithmetic; pending usage is not netted away.",Map(("lossCharge",D(unit.LossCharge)),("stressLoss",D(unit.ScenarioLoss)),("quantity",I(sizingUnits))),Map(("perTradeFraction",D(policy.PerTradeRiskFraction)),("maximumUnits",I(1))));
   if(sizingUnits!=1){
    var lossBudget=Math.Min(authority.PerTradeLossBudget,authority.RiskCapital*policy.PerTradeRiskFraction);
    var decisive=quantityEvidence is{CashFits:false} cashCheck?$"Required cash ${Amount(cashCheck.Cash)} exceeds cached available cash ${Amount(authority.AvailableCash)}."
     :quantityEvidence is{LossFits:false} lossCheck?$"Order loss charge ${Amount(lossCheck.Loss)} exceeds the effective per-trade loss budget ${Amount(lossBudget)} (the lower of published ${Amount(authority.PerTradeLossBudget)} and risk capital ${Amount(authority.RiskCapital)} × {Amount(policy.PerTradeRiskFraction)})."
     :"No qualifying quantity assessment was returned: "+string.Join(", ",sizingReasons)+".";
    if(quantityEvidence is{CashFits:true,LossFits:true} checkedQuantity)foreach(var limitCheck in checkedQuantity.Limits)if(!limitCheck.Fits){var bound=authority.Limits[limitCheck.LimitIndex];decisive=$"{bound.ScopeKind} {bound.ScopeKey} {bound.Measure}: existing exposure {Amount(limitCheck.Existing)} + requested {Amount(Math.Abs(limitCheck.Proposed))} exceeds limit {Amount(bound.Maximum)} {bound.Unit}.";break;}
    return Result(EsDailyBusinessDecision.NotEligible,"RM.NO_FEASIBLE_QUANTITY",$"No Trade: risk sizing permits {sizingUnits} contracts; this order requires 1 {contract} contract. {decisive}");
   }
   if(runtime is null){var proposal=new EsDailySnapshotRiskProposal(EsDailySnapshotRiskProposalCodec.Version,snapshot.Identity.EvaluationId,snapshot.SnapshotHash!,composition!.DecisionId,wireCandidate!.CandidateId,EsDailyCapturedRiskAuthorityCodec.Hash(captured,limits),configHash,recipeId,recipeHash,capital,unit,sizing!,funding.Single(),policy.Environment,captured.AccountAlias,false);
   Check(EsDailySnapshotRiskProposalCodec.CheckCode,"Pure risk proposal only. No grant, reservation, broker order or submission receipt was created.",EsDailySnapshotRiskProposalCodec.Write(proposal),S(EsDailySnapshotRiskProposalCodec.Version));}
   else{runtime.Risk=new(runtime.Snapshot,runtime.Composition!,runtime.Candidate!,captured,configHash,recipeId,recipeHash,capital,unit,typedSizing!,typedFunding.Single(),policy.Environment,captured.AccountAlias){Policy=policy};runtime.AddCheck(EsDailySnapshotRiskProposalCodec.CheckCode,"Performed","Pure risk proposal only. No grant, reservation, broker order or submission receipt was created.",null,EsDailySnapshotRiskProposalCodec.Version,[]);Check(EsDailySnapshotRiskProposalCodec.CheckCode,"Pure risk proposal only. No grant, reservation, broker order or submission receipt was created.",new EsDailyCanonicalValue.Null(),new EsDailyCanonicalValue.Null());}
   return Result(EsDailyBusinessDecision.RiskApproved,"RM.PURE_RISK_APPROVED",$"Risk approved for 1 {contract} contract: cached cash ${Amount(authority.AvailableCash)} and risk capital ${Amount(authority.RiskCapital)} each cover the required ${Amount(capital)} allocation; loss charge ${Amount(unit.LossCharge)}, stress loss ${Amount(unit.ScenarioLoss)} and captured capacity limits permit 1 contract. Order submission requires separate confirmation.");
  }catch(Unavailable missing){var explanation=$"Strategy Error: Risk Management cannot verify {missing.Path}: the required captured {(missing.Configuration?"configuration":"input")} is missing, invalid or inconsistent with this order. No risk approval was issued by this evaluation.";checks.Add(new("RM.MISSING","InputUnavailable",explanation,new EsDailyCanonicalValue.Null(),S(missing.Path),[missing.Path]));return Result(missing.Configuration?EsDailyBusinessDecision.ConfigurationUnavailable:EsDailyBusinessDecision.InputUnavailable,missing.Configuration?"RM.CONFIGURATION_UNAVAILABLE":"RM.INPUT_UNAVAILABLE",explanation,missing.Path);}
 }
 static bool MatchesRuntimeProtection(EsDailyStrategySnapshot snapshot,EsDailyCandidateValues candidate,EsDailyRuntimeBusinessContext runtime)
 {
  try{var threshold=EsDailySnapshotEconomicRules.Wave(snapshot).LockedThreshold;var value=threshold.Value?.NumericType==EsDailyNumericType.Decimal?(double)runtime.EconomicDecimal(threshold,"FrozenProtection.LockedThreshold"):runtime.EconomicFloat(threshold,"FrozenProtection.LockedThreshold");return EsDailySnapshotProtectionMath.MatchesValues(runtime.Snapshot.Strategy,value,candidate);}
  catch(EsDailySnapshotEconomicRules.Missing){return false;}
 }

}




