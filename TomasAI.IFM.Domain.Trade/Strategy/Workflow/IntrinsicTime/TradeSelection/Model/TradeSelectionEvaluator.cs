using System.Globalization;
using TomasAI.IFM.Domain.Trade.Shared;
using System.Text.Json;
using System.Text.Json.Serialization;
using TomasAI.IFM.Application.Serialization;
using TomasAI.IFM.Domain.Portfolio.Shared.Contracts;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.OptionVolatility;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Commands;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.Configuration.TradeSelection;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection;
using static TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.Pipeline.TradeSelection.TradeSelectionContracts;

namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.TradeSelection.Model;
/// <summary>Evaluates the frozen, fund-authorized catalog candidates for one triggering timeframe.</summary>
public sealed class TradeSelectionEvaluator : ITradeSelectionCalculator
{
    static readonly JsonSerializerOptions EvidenceJson = new()
    {
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };
    /// <summary>Calculates a selection using only the supplied frozen evidence.</summary>
    public TradeSelectionResult Calculate(ExecuteTradeSelectionPipelineCommand command) => Evaluate(command);
    public static TradeSelectionResult Evaluate(ExecuteTradeSelectionPipelineCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var(policy, assessmentResult, regimeResult) = ValidateRequest(command);
        return EvaluateCore(command, policy, assessmentResult, regimeResult, null);
    }

    public static TradeSelectionResult EvaluatePrepared(ExecuteTradeSelectionPipelineCommand command, PreparedTradeSelectionConfiguration prepared) =>
        EvaluateCore(command, prepared.Policy, command.AssessmentResultEnvelope.AssessmentResult!, command.RegimeResultEnvelope.RegimeResult!, prepared);

    static TradeSelectionResult EvaluateCore(ExecuteTradeSelectionPipelineCommand command, TradeSelectionParameterSet policy,
        Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment.MarketConditionAssessmentResult assessmentResult,
        Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.RegimeDiscoveryResult regimeResult,
        PreparedTradeSelectionConfiguration? prepared)
    {
        var binding = command.SelectionBinding;
        var authority = binding.PortfolioSnapshot;
        var fund = authority.Fund;
        var portfolioNeutral = binding.SchemaVersion == 2;
        var regime = regimeResult.Decision;
        var assessment = assessmentResult.Assessment;
        var dailyFutures = Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment.DailyFuturesGatePolicy.Applies(command.WorkflowEntityId, assessment);
        var dailyFuturesPolicy = dailyFutures ? assessment.EvidenceItems.First(e => e.Feature == "Policy"
            && Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment.DailyFuturesGatePolicy.IsSupported(e.SourceId)).SourceId : string.Empty;
        Require(regime.IsComplete && regime.Confidence is >= 0 and <= 1 && assessment.AssessmentConfidence is >= 0 and <= 1 && assessment.ConditionType.HasValue, "TS.UPSTREAM.INVALID", "Complete regime and assessment confidence are required.");
        var condition = assessment.ConditionType.Value;
        var directions = portfolioNeutral ? ["Bullish", "Bearish", "Neutral"] : fund.PermittedDirections.Select(NormalizeDirection).ToArray();
        if (!portfolioNeutral)
        {
            foreach (var permission in fund.PermittedConditions)
                Require(Enum.TryParse<Shared.Strategy.Workflow.IntrinsicTime.Pipeline.MarketCondition.Assessment.AssessmentCondition>(permission, false, out var parsed) && Enum.IsDefined(parsed) && !string.Equals(parsed.ToString(), "Undefined", StringComparison.Ordinal), "TS.CONFIG.PERMISSION", "Unknown Fund condition permission.");
            foreach (var asset in fund.EligibleAssetTypes)
                Require(asset is "Futures" or "FuturesOptions", "TS.CONFIG.PERMISSION", "Unsupported Fund asset permission.");
        }

        List<SelectionRuleEvidence> globals = [];
        if (portfolioNeutral)
        {
            Add(globals, "G01", "StrategyUniverse.Identity", binding.StrategyUniverse is { SchemaVersion: 1 }, binding.StrategyUniverse!.WorkflowId, command.WorkflowId.Value, "TS.CONFIG.INVALID");
            Add(globals, "G02", "StrategyUniverse.Deployments", binding.DeploymentSnapshots.Length > 0, binding.DeploymentSnapshots.Length, ">0", "TS.CONFIG.MISSING");
            Add(globals, "G03", "SelectionPolicy.AllowedConditions", policy.AllowedAssessmentConditions.Contains(condition), condition, policy.AllowedAssessmentConditions, "TS.ASSESSMENT.CONDITION");
        }
        else
        {
            Add(globals, "G01", "Authority.OperatingState", authority.Portfolio.OperatingState == PortfolioOperatingState.Active && fund.OperatingState == FundOperatingState.Active, new { Portfolio = authority.Portfolio.OperatingState, Fund = fund.OperatingState }, "Active", "TS.PERMISSION.OPERATING_STATE");
            Add(globals, "G02", "Authority.RiskEnvelope", authority.FinancialPolicy.OperatingState == PortfolioFinancialPolicyState.Active && authority.RiskEnvelope.PermitsNewExposureAt(command.EvaluatedAtUtc), authority.RiskEnvelope.CapacityState, "AvailableOrConstrained", "TS.PERMISSION.ENVELOPE");
            Add(globals, "G03", "Fund.PermittedConditions", fund.PermittedConditions.Contains(condition.ToString(), StringComparer.Ordinal), condition, fund.PermittedConditions, "TS.PERMISSION.CONDITION");
        }

        var restrictions = regime.Restrictions.Concat(assessment.InheritedRestrictions).Distinct().OrderBy(x => (int)x).ToArray();
        Require(restrictions.All(x => Enum.IsDefined(x)), "TS.UPSTREAM.INVALID", "Unknown numeric regime restriction.");
        Add(globals, "G04", "Regime.Restrictions", !restrictions.Intersect(policy.RejectedInheritedRestrictions).Any(), restrictions, policy.RejectedInheritedRestrictions, "TS.REGIME.RESTRICTION");
        Member(globals, "G05", "Regime.Direction", regime.Direction, policy.AllowedRegimeDirections, "TS.REGIME.DIRECTION");
        Add(globals, "G06", "Regime.Confidence", regime.Confidence >= policy.MinimumRegimeConfidence, regime.Confidence, policy.MinimumRegimeConfidence, "TS.REGIME.CONFIDENCE");
        Member(globals, "G07", "Regime.Quality", regime.Quality, policy.AllowedRegimeQualities, "TS.REGIME.QUALITY");
        if (!Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.EmaStackRegimePolicy.Applies(regimeResult))
        {
        Member(globals, "G08", "Regime.TrendPhase", regime.TrendPhase, policy.AllowedTrendPhases, "TS.REGIME.PHASE");
        Member(globals, "G09", "Regime.TrendStrength", regime.TrendStrength, policy.AllowedTrendStrengths, "TS.REGIME.STRENGTH");
        Member(globals, "G10", "Regime.VolatilityLevel", regime.VolatilityLevel, policy.AllowedRegimeVolatilityLevels, "TS.REGIME.VOLATILITY_LEVEL");
        Member(globals, "G11", "Regime.VolatilityChange", regime.VolatilityChange, policy.AllowedRegimeVolatilityChanges, "TS.REGIME.VOLATILITY_CHANGE");
        }
        else
        {
            NotApplicable(globals, "G08", "Regime.TrendPhase", "EmaStack.v1");
            NotApplicable(globals, "G09", "Regime.TrendStrength", "EmaStack.v1");
            NotApplicable(globals, "G10", "Regime.VolatilityLevel", "EmaStack.v1");
            NotApplicable(globals, "G11", "Regime.VolatilityChange", "EmaStack.v1");
        }
        Member(globals, "G12", "Regime.StructureClassification", regime.StructureClassification, policy.AllowedStructureClassifications, "TS.REGIME.STRUCTURE");
        Add(globals, "G13", "Assessment.Confidence", assessment.AssessmentConfidence >= policy.MinimumAssessmentConfidence, assessment.AssessmentConfidence, policy.MinimumAssessmentConfidence, "TS.ASSESSMENT.CONFIDENCE");
        Member(globals, "G14", "Assessment.Condition", condition, policy.AllowedAssessmentConditions, "TS.ASSESSMENT.CONDITION");
        Member(globals, "G15", "Assessment.Liquidity", assessment.LiquidityCondition, policy.AllowedLiquidity, "TS.ASSESSMENT.LIQUIDITY");
        Member(globals, "G16", "Assessment.Session", assessment.SessionState, policy.AllowedSessions, "TS.ASSESSMENT.SESSION");
        Member(globals, "G17", "Assessment.EventRisk", assessment.EventRiskState, policy.AllowedEventRisk, "TS.ASSESSMENT.EVENT");
        Member(globals, "G18", "Assessment.Stress", assessment.StressState, policy.AllowedStress, "TS.ASSESSMENT.STRESS");
        if (dailyFutures) NotApplicable(globals, "G19", "Assessment.Volatility", dailyFuturesPolicy);
        else Member(globals, "G19", "Assessment.Volatility", assessment.VolatilityBehavior, policy.AllowedVolatilityBehavior, "TS.ASSESSMENT.VOLATILITY");
        Member(globals, "G20", "Assessment.TriggerAlignment", assessment.TriggerAlignment, policy.AllowedTriggerAlignment, "TS.ASSESSMENT.TRIGGER");
        Member(globals, "G21", "Assessment.DataQuality", assessment.DataQuality, policy.AllowedAssessmentDataQuality, "TS.ASSESSMENT.DATA_QUALITY");
        VolatilityWorkflowGateResult? volatilityGate = null;
        if (binding.VolatilityInput is { } volatilityInput)
        {
            volatilityGate = VolatilityWorkflowGate.Evaluate(volatilityInput);
            Add(globals, "G22", "OptionVolatility.Dependency", volatilityGate.AllowsNewEntry, new { volatilityInput.FreshnessStatus, SnapshotId = volatilityInput.Snapshot?.SnapshotId, RankStatus = volatilityInput.Snapshot?.RankStatus, PercentileStatus = volatilityInput.Snapshot?.PercentileStatus }, new { Requirement = volatilityInput.Dependency.Requirement, volatilityInput.Dependency.DependencyPolicyId, volatilityInput.Dependency.DependencyPolicyVersion }, "TS." + volatilityGate.ReasonCode);
        }

        var blocker = globals.FirstOrDefault(x => x.Status == SelectionRuleStatus.Rejected)?.ReasonCode;
        if (command.WorkflowView.DailyFuturesEntry is not null)
        {
            var entryReason = DailyFuturesEntryRules.Rejection(command.WorkflowView, regime.Direction, command.EvaluatedAtUtc);
            if (command.WorkflowView.DailyFuturesEntry?.EsDaily is { Decision.Policy: "ES.Daily.MorningBear.ATR10.Drawdown2000.v1" } shortEntry)
            {
                // The complete decision remains in the committed session and frozen request.
                // Do not duplicate that expanding graph in a bounded 4 KB explanation row.
                var d = shortEntry.Decision;
                Add(globals, "G23", "DailyFutures.ITIEntry", entryReason is null, new
                {
                    shortEntry.SessionId, shortEntry.SourceEpoch, shortEntry.DecisionEventLogId,
                    shortEntry.DecisionStreamVersion, shortEntry.DecisionSourceEventId,
                    DecisionSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(MessagePack.MessagePackSerializer.Serialize(d))),
                    d.Policy, d.DcOrdinal, d.SignalOrdinal, d.DcPrice, d.SignalPrice, d.Threshold, d.EntryFraction,
                    DcEma = new { d.DcIndicators.Ema20, d.DcIndicators.Ema50, d.DcIndicators.Ema200 },
                    d.MorningBear, shortEntry.EntryWindowEndUtc, shortEntry.FlattenAtUtc
                }, "Bearish EMA at DC; fixed15; half-threshold entry; signal ATR>=10; cash trailing drawdown2000; RTH", entryReason ?? "");
            }
            else Add(globals, "G23", "DailyFutures.ITIEntry", entryReason is null, command.WorkflowView.DailyFuturesEntry,
                "Strong EMA; armed DC; subsequent Trending beyond 0.25 ATR in the EMA direction; RTH", entryReason ?? "");
            blocker ??= entryReason;
        }
        if (command.WorkflowView.AnalysisOnly)
        {
            Add(globals, "G24", "Workflow.ExecutionPermission", false, "AnalysisOnly", "ExecutionAuthorized", "TS.WORKFLOW.ANALYSIS_ONLY");
            blocker ??= "TS.WORKFLOW.ANALYSIS_ONLY";
        }
        var nodes = prepared?.Nodes ?? binding.CatalogDefinitions.ToDictionary(x => x.Key);
        List<SelectionCandidateDecision> decisions = [];
        var candidates = binding.Candidates.OrderBy(CandidateIdentity, StringComparer.Ordinal).ToArray();
        foreach (var candidate in candidates)
        {
            var variant = nodes[candidate.VariantKey];
            var structure = nodes[candidate.StructureKey];
            if (prepared is null)
            {
                TradeSelectionCatalogCapabilities.ValidateVariant(variant, structure);
                SelectionConstructionPolicy.Read(Policy(binding, candidate.CompositionPolicyReference).PayloadJson).ValidateCandidate(structure, variant);
            }
            var builder = structure.Capabilities.Single(x => string.Equals(x.Role, "builder", StringComparison.Ordinal));
            var rules = policy.VariantRules;
            var specialized = candidate.SpecializedParameterBindings.Where(x => string.Equals(x.Role, "TradeSelectionVariants", StringComparison.Ordinal)).ToArray();
            Require(specialized.Length <= 1, "TS.CONFIG.INVALID", "Multiple specialized selector policies.");
            if (prepared is null && specialized.Length == 1)
                rules = TradeSelectionPolicy.ReadSpecialized(nodes[specialized[0].ParameterSet].SettingsJson, policy).Rules;
            var rule = prepared is not null ? prepared.Rules[candidate.CandidateHash]
                : rules.SingleOrDefault(x => string.Equals(x.BuilderCapabilityCode, builder.Code, StringComparison.Ordinal) && x.BuilderCapabilityVersion == builder.Version && string.Equals(x.Side, variant.Side, StringComparison.Ordinal) && string.Equals(x.Bias, variant.Bias, StringComparison.Ordinal) && string.Equals(x.PremiumMode, variant.PremiumMode, StringComparison.Ordinal)) ?? throw new TradeSelectionValidationException("TS.CONFIG.CAPABILITY_UNSUPPORTED", "No exact variant rule.");
            var comparison = new SelectionComparisonTuple
            {
                Priority = candidate.AssignmentPriority,
                Preference = rule.Preference,
                Deployment = candidate.DeploymentKey,
                Strategy = candidate.StrategyKey,
                Structure = candidate.StructureKey,
                Variant = candidate.VariantKey,
                ProductId = candidate.Product.ProductId,
                AssignmentVersion = candidate.AssignmentVersion
            };
            if (blocker is not null)
            {
                decisions.Add(new() { CandidateHash = candidate.CandidateHash, Status = SelectionCandidateStatus.NotEvaluated, Comparison = comparison, ReasonCodes = [blocker] });
                continue;
            }

            var assignment = portfolioNeutral ? null : authority.Assignments.Single(x => x.AssignmentVersion == candidate.AssignmentVersion && x.TradeStrategyFamily?.CatalogDeployment == candidate.DeploymentKey);
            List<SelectionRuleEvidence> evidence = [];
            var asset = string.Equals(builder.Code, "Future", StringComparison.Ordinal) ? "Futures" : "FuturesOptions";
            if (portfolioNeutral)
            {
                Add(evidence, "C01", "Catalog.Deployment", binding.DeploymentSnapshots.Any(x => x.DeploymentKey == candidate.DeploymentKey), candidate.DeploymentKey, binding.DeploymentSnapshots.Select(x => x.DeploymentKey), "TS.CONFIG.MISSING");
                Add(evidence, "C02", "Candidate.Product", string.Equals(candidate.Product.Symbol, policy.InstrumentRoot, StringComparison.Ordinal) && candidate.Product.ProductId > 0, new { candidate.Product, AssetType = asset }, new { policy.InstrumentRoot }, "TS.CONFIG.PROFILE_MISMATCH");
            }
            else
            {
                Add(evidence, "C01", "Assignment.Deployment", assignment!.IsEffectiveAt(command.EvaluatedAtUtc) && fund.PermittedTradeStrategyFamilies.Any(x => x.CatalogDeployment == candidate.DeploymentKey), candidate.DeploymentKey, fund.PermittedTradeStrategyFamilies.Select(x => x.CatalogDeployment), "TS.PERMISSION.DEPLOYMENT");
                Add(evidence, "C02", "Candidate.Product", fund.UnderlyingUniverse.Contains(candidate.Product.Symbol, StringComparer.Ordinal) && fund.EligibleAssetTypes.Contains(asset, StringComparer.Ordinal) && fund.PermittedTradeFamilies.Contains(assignment.TradeFamily, StringComparer.Ordinal) && string.Equals(assignment.AssetType, asset, StringComparison.Ordinal), new { candidate.Product, AssetType = asset, assignment.TradeFamily }, new { fund.UnderlyingUniverse, fund.EligibleAssetTypes, fund.PermittedTradeFamilies }, "TS.PERMISSION.PRODUCT");
            }

            var bias = string.Equals(variant.Bias, "Balanced", StringComparison.Ordinal) ? "Neutral" : variant.Bias;
            var accepted = regime.Direction.ToString() switch
            {
                "Up" => "Bullish",
                "Down" => "Bearish",
                "Neutral" => "Neutral",
                _ => "Unknown"
            };
            if (command.WorkflowView.DailyFuturesEntry?.EsDaily is { Decision: { Accepted: true } esDecision })
                accepted = esDecision.TradeDirection == 1 ? "Bullish" : "Bearish";
            Add(evidence, "C03", "Candidate.Bias", string.Equals(bias, accepted, StringComparison.Ordinal) && directions.Contains(bias, StringComparer.Ordinal), bias, new { Accepted = accepted, Permitted = directions }, portfolioNeutral ? "TS.VARIANT.DIRECTION" : "TS.PERMISSION.DIRECTION");
            Member(evidence, "C04", "Variant.Direction", regime.Direction, rule.AllowedRegimeDirections, "TS.VARIANT.DIRECTION");
            if (command.WorkflowView.DailyFuturesEntry?.EsDaily is { } boundOpportunity)
                Add(evidence, "C04P", "Variant.EsDailyPolicy", rule.EsDailyPolicy == boundOpportunity.Decision.Policy,
                    rule.EsDailyPolicy, boundOpportunity.Decision.Policy, "TS.ES_DAILY.POLICY_BINDING_MISMATCH");
            else if (rule.EsDailyPolicy is not null)
                Add(evidence, "C04P", "Variant.EsDailyPolicy", false, rule.EsDailyPolicy, "CommittedEsDailyEvidence", "TS.ES_DAILY.EVIDENCE_REQUIRED");
            if (!Shared.Strategy.Workflow.IntrinsicTime.Pipeline.RegimeDiscovery.Model.EmaStackRegimePolicy.Applies(regimeResult))
            {
            Member(evidence, "C05", "Variant.TrendPhase", regime.TrendPhase, rule.AllowedTrendPhases, "TS.VARIANT.PHASE");
            Member(evidence, "C06", "Variant.TrendStrength", regime.TrendStrength, rule.AllowedTrendStrengths, "TS.VARIANT.STRENGTH");
            }
            else
            {
                NotApplicable(evidence, "C05", "Variant.TrendPhase", "EmaStack.v1");
                NotApplicable(evidence, "C06", "Variant.TrendStrength", "EmaStack.v1");
            }
            Member(evidence, "C07", "Variant.Structure", regime.StructureClassification, rule.AllowedStructureClassifications, "TS.VARIANT.STRUCTURE");
            Member(evidence, "C08", "Variant.Condition", condition, rule.AllowedAssessmentConditions, "TS.VARIANT.CONDITION");
            if (dailyFutures) NotApplicable(evidence, "C09", "Variant.Volatility", dailyFuturesPolicy);
            else Member(evidence, "C09", "Variant.Volatility", assessment.VolatilityBehavior, rule.AllowedVolatilityBehavior, "TS.VARIANT.VOLATILITY");
            var rejected = evidence.Where(x => x.Status == SelectionRuleStatus.Rejected).Select(x => x.ReasonCode).ToArray();
            decisions.Add(new() { CandidateHash = candidate.CandidateHash, Comparison = comparison, RuleEvidence = [..evidence], ReasonCodes = rejected, Status = rejected.Length == 0 ? SelectionCandidateStatus.EligibleNotSelected : SelectionCandidateStatus.Ineligible });
        }

        var winner = decisions.Where(x => x.Status == SelectionCandidateStatus.EligibleNotSelected).OrderBy(x => x.Comparison, ComparisonComparer.Instance).FirstOrDefault();
        SelectionCandidateIntent? intent = null;
        if (winner is not null)
        {
            var c = candidates.Single(x => string.Equals(x.CandidateHash, winner.CandidateHash, StringComparison.Ordinal));
            var v = nodes[c.VariantKey];
            intent = new()
            {
                CandidateHash = c.CandidateHash,
                AssignmentVersion = c.AssignmentVersion,
                DeploymentKey = c.DeploymentKey,
                StrategyKey = c.StrategyKey,
                StructureKey = c.StructureKey,
                VariantKey = c.VariantKey,
                Product = c.Product,
                Side = v.Side,
                Bias = v.Bias,
                PremiumMode = v.PremiumMode,
                SelectionPolicyReference = c.SelectionPolicyReference,
                CompositionPolicyReference = c.CompositionPolicyReference,
                SpecializedParameterBindings = c.SpecializedParameterBindings,
                FamilyKeys = c.FamilyKeys
            };
            decisions = decisions.Select(x => ((x.Status != SelectionCandidateStatus.EligibleNotSelected) switch
            {
                true => x,
                _ => x with { Status = x == winner ? SelectionCandidateStatus.Selected : SelectionCandidateStatus.EligibleNotSelected, ReasonCodes = [x == winner ? "TS.SELECTED" : "TS.RANK.LOWER_PREFERENCE"] }})).ToList();
        }

        var reason = ((winner is not null) switch
        {
            true => "TS.SELECTED",
            _ => blocker ?? (candidates.Length == 0 ? "TS.NO_AUTHORIZED_CANDIDATE" : "TS.NO_COMPATIBLE_CANDIDATE")});
        var confidence = Math.Round(Math.Min(regime.Confidence, assessment.AssessmentConfidence.Value), 6, MidpointRounding.ToEven);
        var result = new TradeSelectionResult
        {
            SchemaVersion = 1,
            ResultId = command.CommandId,
            InvocationId = command.CommandId,
            WorkflowId = command.WorkflowId,
            EntityId = command.WorkflowEntityId,
            InputWorkflowRevision = command.InputWorkflowRevision,
            TriggerEventId = command.WorkflowView.TriggerEventId,
            PortfolioId = portfolioNeutral ? 0 : authority.Portfolio.PortfolioId,
            FundId = portfolioNeutral ? 0 : fund.FundId,
            DecisionHorizon = policy.TargetHorizon,
            Outcome = intent is null ? SelectionOutcome.NoTrade : SelectionOutcome.Selected,
            SelectedCandidate = intent,
            DecisionContext = new()
            {
                SchemaVersion = 1,
                RegimeResultEnvelope = command.RegimeResultEnvelope,
                AssessmentResultEnvelope = command.AssessmentResultEnvelope,
                SelectionBinding = binding,
                VolatilityInput = binding.VolatilityInput
            },
            GlobalEvidence = [..globals],
            CandidateDecisions = [..decisions],
            SelectionConfidence = confidence,
            PrimaryReasonCode = reason,
            EvaluatedAtUtc = command.EvaluatedAtUtc,
            ProducedAtUtc = command.EvaluatedAtUtc,
            ValidUntilUtc = new[]
            {
                command.EvaluatedAtUtc.AddSeconds(policy.ResultLifetimeSeconds),
                assessment.ValidUntilUtc.Value,
                binding.ValidUntilUtc,
                command.WorkflowView.ExpiresAtUtc,
                intent is not null && command.WorkflowView.DailyFuturesEntry is { } dailyEntry
                    ? dailyEntry.EsDaily?.FlattenAtUtc ?? dailyEntry.Morning?.FlattenAtUtc ?? DailyFuturesSession.FlattenUtc(dailyEntry.ValueDate)
                    : DateTime.MaxValue
            }.Min(),
            CommonPolicyReference = binding.CommonPolicy,
            AcceptedVolatilityEvidence = volatilityGate?.AllowsNewEntry == true && binding.VolatilityInput?.AcceptedEvidence is { } acceptedVolatility ? acceptedVolatility with
            {
                RuleOutcomeCode = volatilityGate.ReasonCode
            }

            : null,
            SummaryText = intent is null ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{policy.TargetHorizon} {policy.InstrumentRoot}: NoTrade ({reason}); {candidates.Length} candidate(s) evaluated.") : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{policy.TargetHorizon} {policy.InstrumentRoot}: selected {nodes[intent.DeploymentKey].Code}/{nodes[intent.VariantKey].Code} ({intent.Side}, {intent.Bias}, {intent.PremiumMode}); confidence {confidence:F6}.")
        };
        Require(result.SummaryText.Length <= 2048 && MessagePackBinarySerializer.MeasureContent(result) <= policy.MaximumResultPayloadBytes, "TS.CONTRACT.PAYLOAD_SIZE", "Complete selector result exceeds its limit.");
        return result;
    }

    public static string NormalizeDirection(string value) => value switch
    {
        "Up" or "Long" or "Bullish" => "Bullish",
        "Down" or "Short" or "Bearish" => "Bearish",
        "Neutral" => "Neutral",
        _ => throw new TradeSelectionValidationException("TS.CONFIG.PERMISSION", "Unknown Fund direction permission.")};
    static void NotApplicable(List<SelectionRuleEvidence> rows, string id, string path, string policy)
        => Add(rows, id, path, true, new { Applicability = "NotRequired", Policy = policy }, "Not required by the accepted versioned policy", "");

    static void Member<T>(List<SelectionRuleEvidence> rows, string id, string path, T actual, T[] allowed, string reason)
        where T : struct, Enum
    {
        Require(Enum.IsDefined(actual), "TS.UPSTREAM.INVALID", "Unknown numeric value for " + path);
        var unknown = actual.ToString()is "Unknown" or "Undefined";
        Add(rows, id, path, !unknown && allowed.Contains(actual), actual, allowed, unknown ? "TS.EVIDENCE.UNKNOWN" : reason);
    }

    static void Add<TActual, TExpected>(List<SelectionRuleEvidence> rows, string id, string path, bool passed, TActual actual, TExpected expected, string reason)
    {
        var row = new SelectionRuleEvidence
        {
            RuleId = id,
            FieldPath = path,
            Status = passed ? SelectionRuleStatus.Passed : SelectionRuleStatus.Rejected,
            ActualJson = JsonSerializer.Serialize(actual, EvidenceJson),
            ExpectedJson = JsonSerializer.Serialize(expected, EvidenceJson),
            ReasonCode = passed ? string.Empty : reason
        };
        Require(System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(row)) <= 4096, "TS.CONTRACT.PAYLOAD_SIZE", "Evidence row exceeds its limit.");
        rows.Add(row);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034", Justification = "Retain the published comparison type used by trade-selection callers and parity tests.")]
    public sealed class ComparisonComparer : IComparer<SelectionComparisonTuple>
    {
        public static readonly ComparisonComparer Instance = new();
        public int Compare(SelectionComparisonTuple? a, SelectionComparisonTuple? b)
        {
            ArgumentNullException.ThrowIfNull(a);
            ArgumentNullException.ThrowIfNull(b);
            var n = a.Priority.CompareTo(b.Priority);
            if (n != 0)
                return n;
            n = a.Preference.CompareTo(b.Preference);
            if (n != 0)
                return n;
            foreach (var pair in new[]
            {
                (a.Deployment, b.Deployment),
                (a.Strategy, b.Strategy),
                (a.Structure, b.Structure),
                (a.Variant, b.Variant)
            }

            )
            {
                n = StringComparer.Ordinal.Compare(pair.Item1.Id.ToString("D"), pair.Item2.Id.ToString("D"));
                if (n != 0)
                    return n;
                n = pair.Item1.Version.CompareTo(pair.Item2.Version);
                if (n != 0)
                    return n;
            }

            n = a.ProductId.CompareTo(b.ProductId);
            return n != 0 ? n : a.AssignmentVersion.CompareTo(b.AssignmentVersion);
        }
    }
}
