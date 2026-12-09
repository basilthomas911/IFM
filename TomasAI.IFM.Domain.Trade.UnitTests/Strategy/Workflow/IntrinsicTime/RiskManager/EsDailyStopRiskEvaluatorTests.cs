using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;
using TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.OrderComposer;

namespace TomasAI.IFM.Domain.Trade.UnitTests.Strategy.Workflow.IntrinsicTime.RiskManager;

/// <summary>Controlled calculation boundary tests, distinct from historical
/// strategy/Portfolio actor lineage and emulator round-trip qualification.</summary>
public sealed class EsDailyStopRiskEvaluatorTests
{
    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public async Task Actual_composer_stop_evidence_flows_through_evaluator_and_explanation_and_cannot_be_tightened(EsDailyStrategyKind kind)
    {
        var variant=kind==EsDailyStrategyKind.MorningBull?"LongFuture":"ShortFuture";
        var at=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);
        var compositionInput=await CompositionFixture.Command(variant,atUtc:at,contractId:"ES20261218");
        var decision=new EsDailyEntryDecision { Id=Guid.NewGuid(),Policy=EsDailyPolicyIds.For(kind),Accepted=true,
            TradeDirection=kind==EsDailyStrategyKind.MorningBull?1:-1,Threshold=15,TrailDistance=15,
            DcOrdinal=1,SignalOrdinal=2,DcNs=(at.AddSeconds(-1)-DateTime.UnixEpoch).Ticks*100,
            SignalNs=(at-DateTime.UnixEpoch).Ticks*100 };
        var evidence=new EsDailyEntryEvidence { SourceEpoch=Guid.NewGuid(),DecisionEventLogId=10,DecisionStreamVersion=1,
            DecisionSourceEventId=Guid.NewGuid(),SessionId=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","controlled-risk-calculation"),Decision=decision };
        compositionInput=compositionInput with { WorkflowView=compositionInput.WorkflowView with { DailyFuturesEntry=new() { Threshold=15,EsDaily=evidence } } };
        var composition=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer(new Black76ComposerPricer()).Calculate(compositionInput);
        Assert.Equal(CompositionOutcome.Composed,composition.Outcome);
        var candidate=composition.Candidate! with { DeploymentKey=EsDailyPolicyIds.ExecutionDeployment(kind),CandidateHash="" };
        evidence=evidence with { SessionId=evidence.SessionId with { Contract=candidate.Legs[0].InstrumentId } };
        candidate=candidate with { CandidateHash=CompositionHash.Candidate(candidate) };
        composition=composition with { Candidate=candidate };
        var command=await RiskFixture.Command(variant,atUtc:compositionInput.EvaluatedAtUtc,
            actualCompositionCommand:compositionInput,actualCompositionResult:composition,environment:"Emulator");
        var policy=RiskParameterSet.Default(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily) with {
            SchemaVersion=2,Version=2,MaximumUnits=1,PerTradeRiskFraction=.02m,FeePerGrossContract=2.5m,
            FuturesLossBasis=EsDailyStopRiskPolicy.Basis,FuturesRoundTripCommissionUsd=5,FuturesExecutionAllowanceTicks=2 };
        policy.Validate();
        command=command with { Policy=policy.Sizing(),PolicyId=policy.ParameterSetId,PolicyVersion=2,
            ConfigurationPayloadSha256=policy.Hash(),EsDailyStopEvidence=evidence,
            SizingAuthority=command.SizingAuthority with { AvailableCash=50000,RiskCapital=50000,PerTradeLossBudget=1000 },
            Funding=EmulatorMarginModel.Quote(policy,candidate,"controlled-account","Emulator",command.EvaluatedAtUtc,command.ExpiresAtUtc) };
        command=command with { PolicyHash=RiskContracts.Hash(new { command.PolicyId,command.PolicyVersion,command.Policy }),InputSha256="" };
        command=command with { InputSha256=command.Fingerprint() };
        var result=new RiskEvaluator().Calculate(command);
        Assert.Equal(RiskAssessmentOutcome.Approved,result.Outcome); Assert.Equal(1,result.StrategyUnits);
        Assert.Equal(780,result.UnitRisk!.LossCharge);Assert.Equal(780,result.Requirements!.LossCharge);
        Assert.True(result.UnitRisk.ScenarioLoss>50000);Assert.Null(result.UnitRisk.MaximumLoss);
        RiskContracts.ValidateResult(result);
        var explanation=RiskExplanationModel.Create(command,result);
        Assert.Equal(1000,explanation.EffectiveLossBudget); Assert.True(Assert.Single(explanation.Quantities).LossFits);
        // Actual composer -> published typed binding -> Portfolio request, not a hand-authored funding amount.
        var binding=compositionInput.SelectionBinding;
        var definition=binding.CatalogDefinitions.First() with { Key=candidate.DeploymentKey,
            PipelineParameters=[new() { Role="risk-policy",Kind=TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement,
                Id=policy.ParameterSetId,Version=policy.Version,Hash=policy.Hash() }] };
        binding=binding with { SchemaVersion=2,CatalogDefinitions=[definition],PipelinePolicies=[new() {
            Kind=TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogPipelineParameterKind.RiskManagement,
            Id=policy.ParameterSetId,Version=policy.Version,SchemaVersion=policy.SchemaVersion,
            PayloadJson=policy.Serialize(),PayloadSha256=policy.Hash(),
            Status=TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog.CatalogLifecycleStatus.Published,EffectiveFromUtc=at.AddDays(-1) }] };
        var neutral=candidate with { PortfolioId=0,FundId=0,OrderId=0,PrimaryTradeId=0,CandidateHash="" };
        neutral=neutral with { CandidateHash=CompositionHash.Candidate(neutral) };
        var mappedComposition=composition with { Candidate=neutral };
        var view=compositionInput.WorkflowView with { SelectionBinding=binding,CompositionExecution=compositionInput,
            DailyFuturesEntry=new() { Threshold=15,EsDaily=evidence },
            OpeningExecutionRoute=new() { AccountAlias="controlled-account",Environment=BrokerEnvironment.Emulator },
            OrderComposition=compositionInput.WorkflowView.OrderComposition with { Result=StrategyStageResultEnvelope.CreateComposition(mappedComposition) } };
        var request=PortfolioOrderCompositionMapper.CreateRequest(view,101,compositionInput.EvaluatedAtUtc);
        var frozen=Assert.IsType<TomasAI.IFM.Domain.Portfolio.Shared.OrderComposition.PortfolioFuturesFunding>(request.Body.FuturesFunding);
        var quoted=EmulatorMarginModel.Quote(policy,neutral,"controlled-account","Emulator",request.RequestedAtUtc,neutral.ValidUntilUtc).Single();
        Assert.True(frozen.IsValid);Assert.Equal(quoted.Evidence,frozen.Evidence);
        Assert.Equal(25000,frozen.MarginRequirementUsd);Assert.Equal(25000,frozen.MarginFundingUsd);
        Assert.Equal(2.5m,frozen.EntryFeeReserveUsd);Assert.Equal(1000,frozen.VariationReserveUsd);
        Assert.Equal(0,frozen.SettlementPrincipalUsd);Assert.Equal(26002.5m,request.Body.RequiredCapital);
        Assert.Equal(neutral.RiskEvidence.StressLoss,request.Body.StressLoss);
        Assert.Equal(15,request.Body.FuturesStopRisk!.InitialTrailingStopDistance);
        var changed=command with { EsDailyStopEvidence=evidence with { Decision=decision with { Threshold=10,TrailDistance=10 } } };
        Assert.Throws<RiskCalculationException>(()=>new RiskEvaluator().Calculate(changed));
    }
}

