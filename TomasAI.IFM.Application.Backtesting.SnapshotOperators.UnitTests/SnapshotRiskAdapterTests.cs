using System.Collections.Immutable;
using System.Security.Cryptography;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using static SnapshotAdapterFixture;
public sealed class SnapshotRiskAdapterTests
{
 static RiskParameterSet Policy()=>SnapshotRiskFixture.Policy();
 static DateTime Time(long ns)=>DateTime.UnixEpoch.AddTicks(ns/100);
 internal static EsDailyStrategySnapshot Ready(EsDailyStrategyCode code=EsDailyStrategyCode.MorningBull)=>SnapshotRiskFixture.Ready(code);
 internal static EsDailyStrategySnapshot ForSnapshot(EsDailyStrategySnapshot s)=>SnapshotRiskFixture.ForSnapshot(s);
 internal static EsDailyCapturedRiskAuthority Authority(EsDailyStrategySnapshot s)=>SnapshotRiskFixture.Authority(s);
 static EsDailyStrategySnapshot WithAuthority(EsDailyStrategySnapshot s,EsDailyCapturedRiskAuthority a){s=s with{Extensions=s.Extensions.SetItem(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,EsDailyCapturedRiskAuthorityCodec.Write(a)),SnapshotHash=null};return s with{SnapshotHash=EsDailySnapshotWire.Hash(s,Limits)};}
 static EsDailyOperatorResult Composed(EsDailyStrategySnapshot s)
 {
  var selection=Selected(s);var output=new EsDailySnapshotCompositionPolicy().Assess(s,selection);Assert.True(output.Decision==EsDailyBusinessDecision.Composed,output.Explanation);
  return new(){Identity=s.Identity,SnapshotHash=s.SnapshotHash!,DecisionId="controlled-composition",EvaluatorVersion="ControlledCompositionFixture.v1",ReasonCode=output.ReasonCode,Explanation=output.Explanation,Operator=EsDailyOperator.OrderComposition,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=EsDailyBusinessDecision.Composed,PreviousResults=[new(selection.DecisionId,new string('b',64),EsDailyOperator.TradeSelection)],Checks=output.Checks};
 }
 static EsDailyStageAssessment Run(EsDailyStrategySnapshot s)=>new EsDailySnapshotRiskPolicy(Limits).Assess(s,Composed(s));
 [Theory][InlineData(EsDailyStrategyCode.MorningBull,527)][InlineData(EsDailyStrategyCode.MorningBear,2027)][InlineData(EsDailyStrategyCode.AfternoonBullFade,527)][InlineData(EsDailyStrategyCode.AfternoonBearExtension,777)]
 public void FourTargetsProducePureOneContractProposal(EsDailyStrategyCode code,int loss)
 {
  var s=Ready(code);var output=Run(s);Assert.True(output.Decision==EsDailyBusinessDecision.RiskApproved,output.Explanation);
  var proposal=EsDailySnapshotRiskProposalCodec.Read(output.Checks.Single(c=>c.RuleCode==EsDailySnapshotRiskProposalCodec.CheckCode).Actual);
  Assert.Equal(loss,proposal.Unit.LossCharge);Assert.Equal(25000m,proposal.Funding.MarginRequirement);Assert.Equal(50000m,proposal.RequiredAllocationCapital);Assert.Equal(1,proposal.Sizing.StrategyUnits);Assert.False(proposal.SuppliesFinancialAuthority);Assert.Equal("Emulator",proposal.Environment);
  Assert.Equal(proposal.Sizing.Requirements!.ContentHash,FinancialCanonicalHash.Requirements(proposal.Sizing.Requirements));
 }
 [Theory][InlineData(EsDailyStrategyCode.MorningBull)][InlineData(EsDailyStrategyCode.MorningBear)][InlineData(EsDailyStrategyCode.AfternoonBullFade)][InlineData(EsDailyStrategyCode.AfternoonBearExtension)]
 public void ExplicitStoneXRecipeSupportsOneStrategyUnitBelowLegacyFiftyThousand(EsDailyStrategyCode code)
 {
  var s=Ready(code);var p=Policy() with{MarginPerGrossContract=1450m,FeePerGrossContract=4.38m,VariationReservePerGrossContract=15075m,FuturesRoundTripCommissionUsd=4.38m,FuturesExecutionAllowanceTicks=2,PerTradeRiskFraction=1};
  var config=s.Configuration.Value!;
  config=config with{RiskPolicy=P(p.Hash()),MinimumMarginPerContract=D(1450m,"USD"),RequiredCapitalPerContract=D(16529.38m,"USD"),FundingPolicy=P(EsDailyFundingRecipeContract.StoneXPolicyId),
   CostSettings=P(config.CostSettings.Value! with{Items=config.CostSettings.Value!.Items.Select(i=>i.Name switch{"FeePerContract"=>i with{Value=D(2.19m,"USD")},"SlippageTicksPerLeg"=>i with{Value=D(1m,"ticks")},_=>i}).ToImmutableArray()})};
  var bytes=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/stonex-cap15-buffered.candidate.json"));
  var recipe=EsDailyFundingRecipeContract.Bind(bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)),"IsolatedCandidate/StoneX.Cap15.Buffered/v1",Limits);
  var metadata=new EsDailyCanonicalValue.Map(new Dictionary<string,EsDailyCanonicalValue>{{"payloadJson",new EsDailyCanonicalValue.String(p.Serialize())},{"payloadSha256",new EsDailyCanonicalValue.String(p.Hash())},{"environment",new EsDailyCanonicalValue.String("Emulator")}}.ToImmutableArray());
  s=s with{Configuration=P(config),Extensions=s.Extensions.SetItem("ES.Daily.ResolvedRiskPolicy.v1",metadata).SetItem(EsDailyFundingRecipeContract.ExtensionKey,EsDailyFundingRecipeContract.Metadata(recipe))};
  var a=Authority(s);s=WithAuthority(s,a with{Authority=a.Authority with{AvailableCash=30000,RiskCapital=30000,Limits=a.Authority.Limits.Select(l=>l.Measure==CapacityMeasure.GrossContracts?l with{Maximum=15}:l).ToImmutableArray()}});
  var result=Run(s);Assert.True(result.Decision==EsDailyBusinessDecision.RiskApproved,result.Explanation);
  var proposal=EsDailySnapshotRiskProposalCodec.Read(result.Checks.Single(c=>c.RuleCode==EsDailySnapshotRiskProposalCodec.CheckCode).Actual);
  Assert.Equal(16529.38m,proposal.RequiredAllocationCapital);Assert.Equal(1450m,proposal.Funding.MarginRequirement);Assert.Equal(16529.38m,proposal.Funding.MarginFunding+proposal.Funding.EntryFees+proposal.Funding.VariationReserve);
  Assert.False(proposal.SuppliesFinancialAuthority);
 }
 [Theory][InlineData(49999,1000000)][InlineData(1000000,49999)]
 public void AllocationCapitalSeparateFromActualMargin(decimal cash,decimal capital){var s=Ready();var a=Authority(s);s=WithAuthority(s,a with{Authority=a.Authority with{AvailableCash=cash,RiskCapital=capital}});Assert.Equal("RM.INSUFFICIENT_ALLOCATION_CAPITAL",Run(s).ReasonCode);}
 [Fact]public void MissingAuthorityAndPolicyNeverDefault(){var s=Ready();Assert.Equal(EsDailyBusinessDecision.InputUnavailable,Run(s with{Extensions=s.Extensions.Remove(EsDailyCapturedRiskAuthorityCodec.ExtensionKey)}).Decision);Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,Run(s with{Extensions=s.Extensions.Remove("ES.Daily.ResolvedRiskPolicy.v1")}).Decision);Assert.Equal(EsDailyBusinessDecision.ConfigurationUnavailable,Run(s with{Extensions=s.Extensions.Remove(EsDailyFundingRecipeContract.ExtensionKey)}).Decision);}
 [Fact]public void EveryScopedExistingUsageCanRejectOneContract()
 {
  var s=Ready();var a=Authority(s);
  foreach(var limit in a.Authority.Limits){var usage=new CapacityUsed(limit.ScopeKind,limit.ScopeKey,limit.Measure,limit.Unit,10_000_001m,0,0);var changed=WithAuthority(s,a with{Authority=a.Authority with{Usage=[usage]}});Assert.Equal(EsDailyBusinessDecision.NotEligible,Run(changed).Decision);}
 }
 [Fact]public void LossBudgetAndCashRemainIndependentChecks(){var s=Ready();var a=Authority(s);Assert.Equal("RM.NO_FEASIBLE_QUANTITY",Run(WithAuthority(s,a with{Authority=a.Authority with{PerTradeLossBudget=526m}})).ReasonCode);}
 [Fact]public void FutureReceiptAndPartialScopesAreUnavailable(){var s=Ready();var a=Authority(s);Assert.Equal(EsDailyBusinessDecision.InputUnavailable,Run(WithAuthority(s,a with{Receipt=a.Receipt with{AvailableNs=N(At+1)}})).Decision);Assert.Equal(EsDailyBusinessDecision.InputUnavailable,Run(WithAuthority(s,a with{AllScopesCaptured=false})).Decision);}
 [Fact]public void AuthorityCodecRetainsExactDecimalsAllUsageAndReceipt()
 {
  var s=Ready();var a=Authority(s);a=a with{Authority=a.Authority with{AvailableCash=999999.123456789012345678m,Usage=a.Authority.Limits.Select(l=>new CapacityUsed(l.ScopeKind,l.ScopeKey,l.Measure,l.Unit,-1.123456789012345678m,2.987654321098765432m,3m)).ToImmutableArray()}};
  var value=EsDailyCapturedRiskAuthorityCodec.Write(a);var restored=EsDailyCapturedRiskAuthorityCodec.Read(value);Assert.Equal(a.Authority.AvailableCash,restored.Authority.AvailableCash);Assert.Equal(a.Authority.Limits.ToArray(),restored.Authority.Limits.ToArray());Assert.Equal(a.Authority.Usage.ToArray(),restored.Authority.Usage.ToArray());Assert.Equal(EsDailyCapturedRiskAuthorityCodec.Hash(a,Limits),EsDailyCapturedRiskAuthorityCodec.Hash(restored,Limits));
 }
 [Fact]public void MissingOneRequiredScopeAndWrongComposedProtectionCannotApprove()
 {
  var s=Ready();var a=Authority(s);var missing=WithAuthority(s,a with{Authority=a.Authority with{Limits=a.Authority.Limits.RemoveAt(0)}});Assert.Equal(EsDailyBusinessDecision.InputUnavailable,Run(missing).Decision);
  var actual=Composed(s);var candidate=EsDailyComposedCandidateCodec.Read(actual);actual=actual with{Checks=actual.Checks.Select(c=>c.RuleCode==EsDailyComposedCandidateCodec.CheckCode?c with{Actual=EsDailyComposedCandidateCodec.Write(candidate with{TrailDistance=candidate.TrailDistance+.25m})}:c).ToImmutableArray()};Assert.Equal(EsDailyBusinessDecision.InputUnavailable,new EsDailySnapshotRiskPolicy(Limits).Assess(s,actual).Decision);
 }
 [Fact]public void SnapshotMarginUsesExactOriginalQuoteHashFields()
 {
  var p=Policy();var at=Time(At);var end=Time(At+1_000_000_000);var candidateHash=new string('c',64);var q=EmulatorMarginModel.QuoteSnapshot(p,candidateHash,1,"Paper.Synthetic","Emulator",at,end).Single();
  var expected=RiskContracts.Hash(new{PolicyHash=p.Hash(),CandidateHash=candidateHash,executionAccount="Paper.Synthetic",environment="Emulator",evaluatedAtUtc=at,validUntilUtc=end,units=1,gross=1,margin=25000m,fees=1m,variation=1000m});Assert.Equal(expected,q.Evidence.ContentHash);Assert.Equal(26001m,q.MarginFunding+q.EntryFees+q.VariationReserve);
 }
}

