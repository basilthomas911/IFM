using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.OrderComposition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RiskManagement;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.RiskManager.Model;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Host-prepared Portfolio authority, detached before the actor is armed; never supplied by a strategy message.</summary>
public sealed record EsDailyPublishedPortfolioRiskPolicy(EsDailyExecutionPolicy Strategy, long PublishedSourceEventId,
    string PayloadJson, string PayloadHash, RiskSizingAuthority SizingAuthority, FinancialAuthorityReference Authority);

/// <summary>
/// In-memory adapter to the existing pure risk calculations. It has no storage, allocator, broker or remote actor dependency.
/// The runtime owns this immutable prepared policy instance; no foreign cache is consulted during a submission.
/// </summary>
public sealed partial class EsDailyPortfolioRiskEvaluator : IEsDailyPortfolioRiskEvaluator
{
    readonly Guid grantId, generation;
    readonly string manifest;
    readonly Prepared[] policies;
    readonly RiskEvaluator calculator = new();

    public EsDailyPortfolioRiskEvaluator(Guid grantId, Guid generation, string manifest,
        IReadOnlyList<EsDailyPublishedPortfolioRiskPolicy> published)
    {
        if (grantId == Guid.Empty || generation == Guid.Empty || manifest.Length != 64 ||
            published.Count != 4 || published.Select(value => value.Strategy).Distinct().Count() != 4)
            throw new ArgumentException("A complete four-policy Portfolio authority preparation is required.");
        this.grantId = grantId; this.generation = generation; this.manifest = manifest;
        policies = published.Select(value =>
        {
            var policy = RiskParameterSet.Read(value.PayloadJson);
            if (!Enum.IsDefined(value.Strategy) || value.PublishedSourceEventId <= 0 || value.PayloadHash != policy.Hash() ||
                policy.SchemaVersion != 2 || policy.MaximumUnits != 1 ||
                policy.TargetHorizon != TomasAI.IFM.Domain.MarketData.Analytics.Shared.TimeFrameType.Daily ||
                value.SizingAuthority.Environment != "Emulator" || value.SizingAuthority.PortfolioId <= 0 ||
                value.SizingAuthority.FundId <= 0 || value.SizingAuthority.PerTradeLossBudget <= 0 ||
                value.Authority.AuthorityEpoch <= 0)
                throw new ArgumentException("The prepared ES/Daily policy lacks exact committed published authority.");
            // ImmutableArray can still wrap an externally owned array; detach preparation before installing it.
            var authority = MessagePackSerializer.Deserialize<RiskSizingAuthority>(MessagePackSerializer.Serialize(value.SizingAuthority));
            return new Prepared(value.Strategy, policy, authority, value.Authority, value.PublishedSourceEventId);
        }).ToArray();
    }

    public EsDailyPortfolioRiskEvaluation Calculate(EsDailyExecutionGrant grant, EsDailyExecutionProposal proposal, DateTime atUtc)
    {
        try
        {
            if (grant.CapitalPolicy is not null && !EsDailySnapshotRiskInputCodec.IsSnapshot(proposal.RiskCalculationInput))
                return Reject(EsDailyLegacyRouteAdmission.UnsupportedReason);
            if (grant.GrantId != grantId || grant.OwnerGeneration != generation || grant.PolicyHash != manifest ||
                proposal.PolicyHash != manifest || proposal.PayloadHash != EsDailyExecutionPayloadHash.Compute(proposal) ||
                proposal.RiskCalculationInput.Length == 0 || !EsDailySubmissionInputLimits.IsWithinBound(proposal.RiskCalculationInput) ||
                proposal.EvidenceAtUtc > atUtc || atUtc - proposal.EvidenceAtUtc > TimeSpan.FromSeconds(2))
                return Reject("PortfolioRiskPreparationMismatch");
            var prepared = policies.Single(value => value.Strategy == proposal.Strategy);
            if (grant.DeploymentAuthorities is not { Length: 4 } ||
                grant.DeploymentAuthorities.Select(value => value.DeploymentKey).Distinct().Count() != 4 ||
                !grant.DeploymentAuthorities.Contains(prepared.Financial))
                return Reject("PublishedDeploymentGrantMismatch");
            if(EsDailySnapshotRiskInputCodec.IsSnapshot(proposal.RiskCalculationInput))return CalculateSnapshot(prepared,grant,proposal,atUtc);
            var original = MessagePackSerializer.Deserialize<ExecuteRiskManagementPipelineCommand>(proposal.RiskCalculationInput);
            var composition = OrderCompositionContracts.ReadResult(original.CompositionResult);
            var candidate = composition.Candidate;
            var decision = original.EsDailyStopEvidence?.Decision;
            var expectedPolicy = proposal.Strategy switch
            {
                EsDailyExecutionPolicy.MorningBull => EsDailyPolicyIds.Morning,
                EsDailyExecutionPolicy.MorningBear => EsDailyPolicyIds.MorningBear,
                EsDailyExecutionPolicy.AfternoonBullFade => EsDailyPolicyIds.BullFade,
                EsDailyExecutionPolicy.AfternoonBearExtension => EsDailyPolicyIds.BearExtension,
                _ => string.Empty
            };
            if (candidate is null || decision is null || !decision.Accepted || decision.Policy != expectedPolicy ||
                decision.Id != proposal.DecisionId || decision.SignalOrdinal != proposal.SourceOrdinal ||
                decision.TradeDirection != proposal.SignedQuantity || candidate.PortfolioId != grant.PortfolioId ||
                candidate.FundId != grant.FundId || candidate.OrderId != 0 || candidate.PrimaryTradeId != 0 ||
                candidate.Legs.Length != 1 || candidate.Legs[0].InstrumentId != proposal.Contract || candidate.Legs[0].Ratio != 1 ||
                candidate.Legs[0].Side != (proposal.SignedQuantity == 1 ? "Buy" : "Sell") ||
                candidate.Pricing.WorstDebit != proposal.SignedQuantity * proposal.LimitPrice ||
                original.EvaluatedAtUtc != proposal.EvidenceAtUtc || original.ExpiresAtUtc != proposal.ValidUntilUtc ||
                original.InputSha256 != original.Fingerprint() ||
                prepared.Authority.PortfolioId != grant.PortfolioId || prepared.Authority.FundId != grant.FundId ||
                prepared.Authority.DeploymentKey != candidate.DeploymentKey || prepared.Financial.AuthorityEpoch != grant.AuthorityEpoch ||
                prepared.Authority.ValidUntilUtc < proposal.ValidUntilUtc || prepared.Financial.ValidUntilUtc < proposal.ValidUntilUtc)
                return Reject("PortfolioRiskInputBindingInvalid");
            var evidence = original.EsDailyStopEvidence!;
            var signalAt = DateTime.UnixEpoch.AddTicks(decision.SignalNs / 100);
            if (signalAt > atUtc || atUtc - signalAt > TimeSpan.FromSeconds(2) ||
                DateOnly.FromDateTime(signalAt) != evidence.SessionId.Date || evidence.EntryWindowEndUtc.Kind != DateTimeKind.Utc ||
                evidence.FlattenAtUtc.Kind != DateTimeKind.Utc || atUtc >= evidence.EntryWindowEndUtc || atUtc >= evidence.FlattenAtUtc ||
                proposal.ValidUntilUtc > evidence.EntryWindowEndUtc || proposal.ValidUntilUtc > evidence.FlattenAtUtc)
                return Reject("StrategyDecisionExpired");
            var sizing = prepared.Policy.Sizing();
            var command = original with
            {
                Policy = sizing, PolicyId = prepared.Policy.ParameterSetId, PolicyVersion = prepared.Policy.Version,
                PolicyHash = RiskContracts.Hash(new { PolicyId = prepared.Policy.ParameterSetId, PolicyVersion = (long)prepared.Policy.Version, Policy = sizing }),
                ConfigurationPayloadSha256 = prepared.Policy.Hash(), Authority = prepared.Financial,
                SizingAuthority = prepared.Authority with { EvaluatedAtUtc = original.EvaluatedAtUtc,
                    ValidUntilUtc = original.ExpiresAtUtc, AvailableCash = Math.Min(prepared.Authority.AvailableCash, grant.AvailableCash) },
                Funding = EmulatorMarginModel.Quote(prepared.Policy, candidate, grant.AccountAlias, "Emulator", original.EvaluatedAtUtc, original.ExpiresAtUtc),
                IncrementalLossReserve = prepared.Policy.IncrementalLossReserve, InputSha256 = string.Empty
            };
            command = command with { InputSha256 = command.Fingerprint() };
            var result = calculator.Calculate(command);
            return result.Outcome == RiskAssessmentOutcome.Approved && result.StrategyUnits == 1 && result.Requirements is not null
                ? new(true, "PublishedPortfolioPolicyApproved", result.Requirements,
                    new(prepared.Policy.ParameterSetId, prepared.Policy.Version, prepared.Policy.Hash(), prepared.SourceEventId, result.Requirements.ContentHash))
                : Reject(result.Reasons.FirstOrDefault() ?? "PublishedPortfolioPolicyRejected");
        }
        catch (ArgumentException failure) { return Reject(failure is RiskCalculationException risk ? risk.ReasonCode : "PortfolioRiskInputInvalid"); }
        catch (MessagePackSerializationException) { return Reject("PortfolioRiskInputInvalid"); }
        catch (InvalidOperationException) { return Reject("PortfolioRiskInputInvalid"); }
    }

    static EsDailyPortfolioRiskEvaluation Reject(string reason) => new(false, reason);
    sealed record Prepared(EsDailyExecutionPolicy Strategy, RiskParameterSet Policy, RiskSizingAuthority Authority,
        FinancialAuthorityReference Financial, long SourceEventId);
}
