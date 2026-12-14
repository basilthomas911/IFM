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
public sealed partial class EsDailyStopRiskEvaluatorTests
{
    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBear, 1)]
    [InlineData(EsDailyStrategyKind.MorningBear, 2)]
    [InlineData(EsDailyStrategyKind.MorningBull, 1)]
    [InlineData(EsDailyStrategyKind.MorningBull, 2)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, 1)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade, 2)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, 1)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension, 2)]
    public async Task Actual_composer_stop_evidence_flows_through_evaluator_and_explanation_and_cannot_be_tightened(EsDailyStrategyKind kind, int graphVersion)
        => await VerifyPolicy(kind, graphVersion, false);

    [Theory]
    [InlineData(EsDailyStrategyKind.MorningBull)]
    [InlineData(EsDailyStrategyKind.MorningBear)]
    [InlineData(EsDailyStrategyKind.AfternoonBullFade)]
    [InlineData(EsDailyStrategyKind.AfternoonBearExtension)]
    public async Task Genuine_session_decision_and_monitor_open_and_close_through_the_single_actor(EsDailyStrategyKind kind)
        => await VerifyPolicy(kind, 2, true);

    static async Task VerifyPolicy(EsDailyStrategyKind kind, int graphVersion, bool native)
    {
        Assert.True(EsDailyPolicyIds.IsExecutionDeployment(kind,EsDailyPolicyIds.ExecutionDeployment(kind) with { Version=graphVersion }));
        Assert.False(EsDailyPolicyIds.IsExecutionDeployment(kind,EsDailyPolicyIds.ExecutionDeployment(kind) with { Version=3 }));
        var morningBear = kind == EsDailyStrategyKind.MorningBear;
        var distance = morningBear ? 40m : 15m;
        var lossBudget = morningBear ? 2500m : 1000m;
        var variant=kind==EsDailyStrategyKind.MorningBull?"LongFuture":"ShortFuture";
        var at=new DateTime(2026,11,4,native && kind is EsDailyStrategyKind.AfternoonBullFade or EsDailyStrategyKind.AfternoonBearExtension ? 18 : 14,native ? 35 : 30,0,DateTimeKind.Utc);
        var compositionInput=await CompositionFixture.Command(variant,atUtc:at,contractId:"ES20261218");
        var decision=new EsDailyEntryDecision { Id=Guid.NewGuid(),Policy=EsDailyPolicyIds.For(kind),Accepted=true,
            TradeDirection=kind==EsDailyStrategyKind.MorningBull?1:-1,Threshold=15,TrailDistance=distance, EntryFraction=morningBear ? .5m : .25m,
            MorningBear=morningBear ? new(new() { Atr14=10 }, new()) : null,
            DcOrdinal=1,SignalOrdinal=2,DcNs=(at.AddSeconds(-1)-DateTime.UnixEpoch).Ticks*100,
            SignalNs=(at-DateTime.UnixEpoch).Ticks*100 };
        var evidence=new EsDailyEntryEvidence { SourceEpoch=Guid.NewGuid(),DecisionEventLogId=10,DecisionStreamVersion=1,
            DecisionSourceEventId=Guid.NewGuid(),SessionId=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","controlled-risk-calculation"),Decision=decision,
            EntryWindowEndUtc=at.AddMinutes(20),FlattenAtUtc=at.AddHours(1) };
        compositionInput=compositionInput with { WorkflowView=compositionInput.WorkflowView with { DailyFuturesEntry=new() { Threshold=15,EsDaily=evidence } } };
        var composition=new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer(new Black76ComposerPricer()).Calculate(compositionInput);
        Assert.Equal(CompositionOutcome.Composed,composition.Outcome);
        EsDailySessionDefinition? session = null;
        if (native)
        {
            session = NativeSession(kind, composition.Candidate!.Pricing.WorstDebit * decision.TradeDirection, compositionInput.EvaluatedAtUtc);
            decision = Assert.Single(session.Decisions, value => value.Policy == EsDailyPolicyIds.For(kind));
            Assert.True(decision.Accepted, decision.Reason);
            evidence = evidence with { Decision = decision, SourceEpoch = session.Activation.SourceEpoch, SessionId = session.Id,
                EntryWindowEndUtc = at.AddMinutes(10), FlattenAtUtc = session.Activation.FlattenUtc };
            compositionInput = compositionInput with { WorkflowView = compositionInput.WorkflowView with
                { DailyFuturesEntry = compositionInput.WorkflowView.DailyFuturesEntry! with { EsDaily = evidence } } };
            composition = new TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model.OrderComposer(new Black76ComposerPricer()).Calculate(compositionInput);
            Assert.Equal(CompositionOutcome.Composed, composition.Outcome);
        }
        var candidate=composition.Candidate! with { DeploymentKey=EsDailyPolicyIds.ExecutionDeployment(kind) with { Version=graphVersion },CandidateHash="" };
        evidence=evidence with { SessionId=evidence.SessionId with { Contract=candidate.Legs[0].InstrumentId } };
        candidate=candidate with { CandidateHash=CompositionHash.Candidate(candidate) };
        composition=composition with { Candidate=candidate };
        var command=await RiskFixture.Command(variant,atUtc:compositionInput.EvaluatedAtUtc,
            actualCompositionCommand:compositionInput,actualCompositionResult:composition,environment:"Emulator");
        var policy=RiskParameterSet.Default(TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily) with {
            SchemaVersion=2,Version=2,MaximumUnits=1,PerTradeRiskFraction=morningBear ? .05m : .02m,FeePerGrossContract=2.5m,
            FuturesLossBasis=EsDailyStopRiskPolicy.Basis,FuturesRoundTripCommissionUsd=5,FuturesExecutionAllowanceTicks=2 };
        policy.Validate();
        command=command with { Policy=policy.Sizing(),PolicyId=policy.ParameterSetId,PolicyVersion=2,
            ConfigurationPayloadSha256=policy.Hash(),EsDailyStopEvidence=evidence,
            SizingAuthority=command.SizingAuthority with { AvailableCash=50000,RiskCapital=50000,PerTradeLossBudget=lossBudget },
            Funding=EmulatorMarginModel.Quote(policy,candidate,"controlled-account","Emulator",command.EvaluatedAtUtc,command.ExpiresAtUtc) };
        command=command with { PolicyHash=RiskContracts.Hash(new { command.PolicyId,command.PolicyVersion,command.Policy }),InputSha256="" };
        command=command with { InputSha256=command.Fingerprint() };
        if (morningBear)
        {
            var insufficient = command with { SizingAuthority = command.SizingAuthority with { PerTradeLossBudget = 1000 }, InputSha256 = "" };
            insufficient = insufficient with { InputSha256 = insufficient.Fingerprint() };
            Assert.Equal(RiskAssessmentOutcome.Rejected, new RiskEvaluator().Calculate(insufficient).Outcome);
        }
        var result=new RiskEvaluator().Calculate(command);
        Assert.Equal(RiskAssessmentOutcome.Approved,result.Outcome); Assert.Equal(1,result.StrategyUnits);
        Assert.Equal(distance*50+30,result.UnitRisk!.LossCharge);Assert.Equal(distance*50+30,result.Requirements!.LossCharge);
        Assert.True(result.UnitRisk.ScenarioLoss>50000);Assert.Null(result.UnitRisk.MaximumLoss);
        RiskContracts.ValidateResult(result);
        var preparedActor = VerifySingleActorPublishedPolicyCalculation(command, composition, policy, kind, result);
        if (session is not null) await SingleActorRoundTrip(preparedActor, evidence, session, result.Requirements!);
        var explanation=RiskExplanationModel.Create(command,result);
        Assert.Equal(lossBudget,explanation.EffectiveLossBudget); Assert.True(Assert.Single(explanation.Quantities).LossFits);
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
        Assert.Equal(distance,request.Body.FuturesStopRisk!.InitialTrailingStopDistance);
        var changed=command with { EsDailyStopEvidence=evidence with { Decision=decision with { Threshold=10,TrailDistance=10 } } };
        Assert.Throws<RiskCalculationException>(()=>new RiskEvaluator().Calculate(changed));
    }
    static PreparedActorCalculation VerifySingleActorPublishedPolicyCalculation(
        TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands.ExecuteRiskManagementPipelineCommand input,
        OrderCompositionResult composition, RiskParameterSet policy, EsDailyStrategyKind kind, RiskAssessmentResult expected)
    {
        var candidate = composition.Candidate! with { OrderId = 0, PrimaryTradeId = 0, CandidateHash = "" };
        candidate = candidate with { CandidateHash = CompositionHash.Candidate(candidate) };
        var command = input with { CompositionResult = StrategyStageResultEnvelope.CreateComposition(composition with { Candidate = candidate }), InputSha256 = "" };
        command = command with { InputSha256 = command.Fingerprint() };
        var generation = Guid.NewGuid();
        var manifest = new string('a', 64);
        var grant = new TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionGrant { GrantId = Guid.NewGuid(),
            OwnerGeneration = generation, PolicyHash = manifest, PortfolioId = candidate.PortfolioId, FundId = candidate.FundId,
            AuthorityEpoch = command.Authority.AuthorityEpoch, AccountAlias = "controlled-account", AvailableCash = 50000,
            CommittedEventId = 1, ValidUntilUtc = command.ExpiresAtUtc, ExactContract = candidate.Legs[0].InstrumentId,
            Lane = "Emulator/controlled-account/ES/Daily" };
        var strategy = kind switch
        {
            EsDailyStrategyKind.MorningBull => TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.MorningBull,
            EsDailyStrategyKind.MorningBear => TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.MorningBear,
            EsDailyStrategyKind.AfternoonBullFade => TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.AfternoonBullFade,
            _ => TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.AfternoonBearExtension
        };
        var published = Enum.GetValues<TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy>()
            .Select(value =>
            {
                var family = value switch {
                    TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.MorningBull => EsDailyStrategyKind.MorningBull,
                    TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.MorningBear => EsDailyStrategyKind.MorningBear,
                    TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionPolicy.AfternoonBullFade => EsDailyStrategyKind.AfternoonBullFade,
                    _ => EsDailyStrategyKind.AfternoonBearExtension };
                var key = EsDailyPolicyIds.ExecutionDeployment(family) with { Version = candidate.DeploymentKey.Version };
                return new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPublishedPortfolioRiskPolicy(
                    value, 100, policy.Serialize(), policy.Hash(), command.SizingAuthority with { DeploymentKey = key },
                    command.Authority with { DeploymentKey = key });
            }).ToArray();
        grant = grant with { DeploymentAuthorities = published.Select(value => value.Authority).ToArray() };
        var evaluator = new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPortfolioRiskEvaluator(
            grant.GrantId, generation, manifest, published);
        var selection = command.SelectionResult.SelectionResult!;
        var selectedEnvelope = StrategyStageResultEnvelope.CreateSelection(selection with
            { SelectedCandidate = selection.SelectedCandidate! with { DeploymentKey = candidate.DeploymentKey } });
        composition = composition with { DecisionContext = composition.DecisionContext with { SelectionResultHash = selectedEnvelope.PayloadSha256 } };
        var neutral = candidate with { PortfolioId = 0,FundId = 0,CandidateHash = "" };
        neutral = neutral with { CandidateHash = CompositionHash.Candidate(neutral) };
        var view = new IntrinsicTimeStrategyWorkflowView
        {
            EntityId = command.WorkflowEntityId, WorkflowId = command.WorkflowId, WorkflowRevision = command.InputWorkflowRevision-1,
            CorrelationId = command.CorrelationId, Status = WorkflowStrategyMachineStatus.Started,CurrentStage = StrategyWorkflowStage.RiskManagement,
            ExpiresAtUtc = command.ExpiresAtUtc, RegimeDiscovery = new() { Result = command.RegimeResult },
            MarketCondition = new() { Result = command.MarketConditionResult },TradeSelection = new() { Result = selectedEnvelope },
            OrderComposition = new() { Result = StrategyStageResultEnvelope.CreateComposition(composition with { Candidate = neutral }),
                SourceEventId = command.CompositionResult.ResultId },
            CompositionExecution = new() { MarketSnapshot = command.MarketSnapshot }, DailyFuturesEntry = new() { EsDaily = command.EsDailyStopEvidence }
        };
        grant = grant with { BookId = 1,GrantRevision = 1,
            Envelope = TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperRoute.Envelope(published) };
        var used = new CapacityUsed(CapacityScopeKind.Fund,FinancialScopeKeys.Fund(candidate.FundId),
            CapacityMeasure.GrossNotional,CapacityUnit.Usd,0,64.25m,0);
        Assert.Equal(grant.Envelope.GrossNotional-64.25m,
            TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperRoute.Envelope(published,[used]).GrossNotional);
        command = TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPaperRoute.Prepare(view,grant,published,
            command.EvaluatedAtUtc,out var selected);
        Assert.Equal(strategy,selected.Strategy);
        var decision = command.EsDailyStopEvidence!.Decision;
        var permit = new TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailyExecutionHostPermit();
        var producer = new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyExecutionCommandProducer(
            permit, new RiskBoundaryClock(command.EvaluatedAtUtc));
        Assert.False(producer.TryCreateOpening(command, strategy, out _, out _));
        producer.Publish(grant, new() { CoverageComplete = true, BrokerOwnerEpoch = 1, SnapshotRevision = 1,
            ObservedAtUtc = command.EvaluatedAtUtc }, permit);
        Assert.True(producer.TryCreateOpening(command, strategy, out var produced, out var reason), reason);
        var proposal = produced!.Proposal!;
        Assert.Equal(0, produced.OrderId); Assert.Equal(0, produced.TradeId);
        Assert.Empty(proposal.Requirements.ContentHash); // The producer cannot authorize itself; the actor calculates risk once.
        var actual = evaluator.Calculate(grant, proposal, command.EvaluatedAtUtc);
        Assert.True(actual.Approved, actual.Reason);
        Assert.Equal(expected.Requirements!.ContentHash, actual.Requirements!.ContentHash);
        Assert.Equal(expected.UnitRisk!.LossCharge, actual.Requirements.LossCharge);
        Assert.Equal(policy.ParameterSetId, actual.Evidence!.PolicyId);
        Assert.Equal(policy.Hash(), actual.Evidence.PolicyPayloadHash);
        Assert.Equal(100, actual.Evidence.PublishedSourceEventId);
        Assert.Equal(actual.Requirements.ContentHash, actual.Evidence.RequirementsHash);
        Assert.False(evaluator.Calculate(grant with { OwnerGeneration = Guid.NewGuid() }, proposal, command.EvaluatedAtUtc).Approved);
        Assert.False(evaluator.Calculate(grant, proposal with { LimitPrice = proposal.LimitPrice + .25m }, command.EvaluatedAtUtc).Approved);
        var tightened = command with { EsDailyStopEvidence = command.EsDailyStopEvidence with
            { Decision = decision with { TrailDistance = .25m } }, InputSha256 = "" };
        tightened = tightened with { InputSha256 = tightened.Fingerprint() };
        var bad = proposal with { RiskCalculationInput = MessagePack.MessagePackSerializer.Serialize(tightened) };
        bad = bad with { PayloadHash = TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model.EsDailyExecutionPayloadHash.Compute(bad) };
        Assert.False(evaluator.Calculate(grant, bad, command.EvaluatedAtUtc).Approved);
        var restrictive = new TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPortfolioRiskEvaluator(
            grant.GrantId, generation, manifest, published.Select(value => value with
                { SizingAuthority = value.SizingAuthority with { PerTradeLossBudget = 1 } }).ToArray());
        Assert.False(restrictive.Calculate(grant, proposal, command.EvaluatedAtUtc).Approved);
        producer.Invalidate(permit);
        Assert.False(producer.TryCreateOpening(command, strategy, out _, out _));
        return new(grant, produced!, evaluator);
    }

    sealed class RiskBoundaryClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    sealed record PreparedActorCalculation(
        TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.EsDailyExecutionGrant Grant,
        TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily.SubmitEsDailyOpeningCommand Opening,
        TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets.EsDailyPortfolioRiskEvaluator Evaluator);
}

