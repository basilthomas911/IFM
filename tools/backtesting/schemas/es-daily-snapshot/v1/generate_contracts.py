from pathlib import Path
import json
root=Path(__file__).resolve().parents[5]
out=root/'TomasAI.IFM.Application.Contracts.Trade/Strategy/Workflow/IntrinsicTime/EsDaily/Snapshots'
out.mkdir(parents=True,exist_ok=True)
# All business properties are envelopes. This table is the exact versioned field catalog.
sections={
'ObservationCut':{'signalCreatedNs':'Number','exchangeEventNs':'Number','originalCreatedOnNs':'Number','generatedNs':'Number','receivedNs':'Number','capturedNs':'Number','knowledgeCutNs':'Number','sourceEpoch':'string','sourceOrdinal':'Number','providerSequence':'Number','sessionRevision':'Number','clockDomain':'string'},
'SourceReceipt':{'sourceId':'string','sourceVersion':'string','eventId':'string','streamId':'string','streamRevision':'Number','logId':'Number','sourceEpoch':'string','sourceOrdinal':'Number','eventNs':'Number','observedNs':'Number','calculatedNs':'Number','availableNs':'Number','knownThroughNs':'Number','knownThroughOrdinal':'Number','clockDomain':'string','payloadSha256':'string','lineageSha256':'string','manifestId':'string'},
'InstrumentSession':{'contract':'string','rolloverReceipt':'SourceReceipt','rolloverEffectiveNs':'Number','valueDate':'string','calendarId':'string','calendarVersion':'string','exchangeTimezone':'string','rthStartNs':'Number','rthEndNs':'Number','isTradingSession':'Flag','isHoliday':'Flag','isShortened':'Flag','windows':'WindowRoster','flattenNs':'Number','tickSize':'Number','multiplier':'Number','currency':'string'},
'Window':{'windowId':'string','startNs':'Number','endNs':'Number'},
'Trigger':{'publicationId':'string','publicationKind':'string','correlationId':'string','causationId':'string','price':'Number','size':'Number','mode':'string','trend':'string','sourceId':'string','datasetId':'string','publisherId':'string','payloadSha256':'string','checkpointReceipt':'SourceReceipt'},
'EventFact':{'observationId':'string','sourceOrdinal':'Number','eventNs':'Number','price':'Number'},
'WaveFacts':{'clockId':'string','detectorPolicyId':'string','checkpointId':'string','waveId':'string','direction':'string','dc':'EventFact','lockedThreshold':'Number','dcInRth':'Flag','replacement':'EventFact','first15Crossing':'EventFact','first25Crossing':'EventFact','firstHalfCrossing':'EventFact','firstExtension':'EventFact','firstStrictAboveFullThreshold':'EventFact','knownThrough':'SourceReceipt'},
'IndicatorFacts':{'ema20':'Number','ema50':'Number','ema200':'Number','atr14':'Number','cohortId':'string','intervalNs':'Number','barEndNs':'Number','publishedNs':'Number','observedNs':'Number','availableNs':'Number','warm':'Flag','valid':'Flag','completionPolicyId':'string','emaReceipt':'SourceReceipt','atrReceipt':'SourceReceipt'},
'MorningBullFeatures':{'precedingDownDc':'EventFact','atrRatio':'Number','reversalEfficiency':'Number','vwapDistanceT':'Number','rthReturnT':'Number','first15DownsideT':'Number','derivation':'SourceReceipt'},
'GuardManifest':{'forecastMonth':'string','historyStartDate':'string','historyEndDateExclusive':'string','expectedSessions':'SessionRoster','eligibleSessions':'SessionRoster','atrQ40':'Number','efficiencyQ40':'Number','vwapQ80':'Number','rthReturnQ80':'Number','downsideQ60':'Number','atrSamples':'Number','efficiencySamples':'Number','vwapSamples':'Number','rthReturnSamples':'Number','downsideSamples':'Number','sourceMaximumNs':'Number','calculationReceipt':'SourceReceipt','publicationReceipt':'SourceReceipt','manifest':'PreparationManifest','effectivityStartNs':'Number','effectivityEndNs':'Number'},
'SessionSummary':{'valueDate':'string','sessionId':'string','eligible':'Flag','complete':'Flag','resolvedWaves':'Number','failedWaves':'Number','receipt':'SourceReceipt'},
'H2Manifest':{'clockId':'string','direction':'string','expectedSessions':'SessionRoster','eligibleSessions':'SessionRoster','resolvedWaves':'Number','failedWaves':'Number','failureSeverity':'Number','maximumSourceNs':'Number','completionReceipt':'SourceReceipt','manifest':'PreparationManifest'},
'PressureFacts':{'recentStartExclusiveNs':'Number','recentEndInclusiveNs':'Number','baselineStartExclusiveNs':'Number','baselineEndInclusiveNs':'Number','recentVolume':'Number','baselineVolume':'Number','baselineUsableSeconds':'Number','activity':'Number','efficiency':'Number','gapThresholdSeconds':'Number','gapVolume':'Number','gapVolumeShare':'Number','qualification':'string','fallbackReason':'string','maximumSourceNs':'Number','receipt':'SourceReceipt'},
'MarketFacts':{'bid':'Number','ask':'Number','bidSize':'Number','askSize':'Number','spread':'Number','lastTrade':'Number','lastTradeSize':'Number','quoteReceipt':'SourceReceipt','tradeReceipt':'SourceReceipt','feedGeneration':'string','feedContinuous':'Flag','feedHealthy':'Flag','feedReceipt':'SourceReceipt','currentIndicators':'IndicatorFacts','economicEvents':'EconomicEventRoster','eventCoverageStartNs':'Number','eventCoverageEndNs':'Number','eventCoverageReceipt':'SourceReceipt'},
'EconomicEvent':{'eventId':'string','startNs':'Number','endNs':'Number','kind':'string','severity':'string','receipt':'SourceReceipt'},
'ResolvedConfiguration':{'bundleId':'string','policyId':'string','policyVersion':'string','contentSha256':'string','enabled':'Flag','effectiveStartNs':'Number','effectiveEndNs':'Number','signalMaximumAge':'Number','quoteMaximumAge':'Number','lastTradeMaximumAge':'Number','feedStatusMaximumAge':'Number','futureClockSkew':'Number','completedCohortPolicy':'string','calendarCoveragePolicy':'string','coverageLimits':'PolicyScalars','costSettings':'PolicyScalars','riskSettings':'PolicyScalars','fundingSettings':'PolicyScalars','quantitySettings':'PolicyScalars','constructionSettings':'PolicyScalars','pricingSettings':'PolicyScalars','roundingSettings':'PolicyScalars','guardApplicability':'string','pressureApplicability':'string','constructionPolicy':'string','pricingPolicy':'string','roundingPolicy':'string','costPolicy':'string','riskPolicy':'string','fundingPolicy':'string','quantityPolicy':'string','minimumMarginPerContract':'Number','requiredCapitalPerContract':'Number','maximumQuantity':'Number','riskLimit':'Number','publicationReceipt':'SourceReceipt'},
'CatalogAssignment':{'strategyId':'string','deploymentId':'string','variantId':'string','productId':'string','capabilityVersion':'string','capabilitySha256':'string','assignmentScope':'string','assignmentRevision':'Number','effectiveStartNs':'Number','effectiveEndNs':'Number','permittedWaveRegime':'string','permittedOrderBias':'string','esPermitted':'Flag','futuresPermitted':'Flag','maximumQuantity':'Number','receipt':'SourceReceipt'},
'PreparationManifest':{'preparationId':'string','kind':'string','state':'string','targetMonth':'string','targetSession':'string','algorithmId':'string','algorithmVersion':'string','quantileConvention':'string','schemaVersion':'string','contentSha256':'string','lineageSha256':'string','sourceCutoffNs':'Number','maximumSourceNs':'Number','expectedSessions':'SessionRoster','eligibleSessions':'SessionRoster','sampleCounts':'PolicyScalars','calculationReceipt':'SourceReceipt','publicationReceipt':'SourceReceipt','availableNs':'Number'},
'FinancialObservation':{'accountId':'string','ownerId':'string','ownerRevision':'Number','cash':'Number','availableCapital':'Number','exposure':'Number','positions':'PolicyScalars','pendingOpenings':'PolicyScalars','limits':'PolicyScalars','usage':'PolicyScalars','assignmentState':'string','grantId':'string','grantRevision':'Number','observedNs':'Number','receipt':'SourceReceipt'},
'PriorContext':{'opportunityKey':'string','knownConsumed':'Flag','consumptionReceipt':'SourceReceipt','predecessors':'ResultReferences','groupContextSha256':'string'},
'Provenance':{'classification':'string','sourceModelId':'string','sourceModelVersion':'string','derivationId':'string','sourceSegments':'ManifestReferences','receipt':'SourceReceipt'},
'ProtectionPolicy':{'instructionId':'string','trailRule':'string','trailDistance':'Number','trailRoundingRule':'string','normalExitRule':'string','signalProtectionReference':'Number','targetRule':'string','logicalTarget':'Number','executableTargetTicks':'Number','executableTargetPrice':'Number','drawdownAmount':'Number','openingCostTreatment':'string','capabilityReceipt':'SourceReceipt'},
'MorningBullPayload':{'wave':'WaveFacts','features':'MorningBullFeatures','guard':'GuardManifest','pressure':'PressureFacts','history':'H2Manifest','protection':'ProtectionPolicy'},
'MorningBearPayload':{'wave':'WaveFacts','signalIndicators':'IndicatorFacts','protection':'ProtectionPolicy'},
'AfternoonBullFadePayload':{'wave':'WaveFacts','pressure':'PressureFacts','history':'H2Manifest','protection':'ProtectionPolicy'},
'AfternoonBearExtensionPayload':{'wave':'WaveFacts','pressure':'PressureFacts','history':'H2Manifest','originalEventWindow':'Window','protection':'ProtectionPolicy'},
'FillBoundMonitoringContext':{'openingSnapshotId':'string','openingInstructionId':'string','actualOrderReceipt':'SourceReceipt','actualFillReceipt':'SourceReceipt','actualFillPrice':'Number','actualFillQuantity':'Number','actualOpeningFees':'Number','positionReceipt':'SourceReceipt','protectionReceipt':'SourceReceipt','laterObservation':'EventFact','nativeExtension':'EventFact','quote':'MarketFacts','flattenReceipt':'SourceReceipt','closingReceipt':'SourceReceipt','cashJournalReceipt':'SourceReceipt'}
}
# Source receipts do not recursively contain envelopes requiring receipts ad infinitum: finite graphs only.
# Their fields are ordinary envelopes but absent receipts serialize as null.
ns='TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots'
head='using System.Collections.Immutable;\nusing System.Text.Json;\nusing System.Text.Json.Serialization;\n\nnamespace '+ns+';\n\n'
base='''/// <summary>Versioned technical representation, never a business-readiness verdict.</summary>
public sealed record EsDailySchema(string Name, int Major = 1, int Minor = 0, string EncodingVersion = "EsDailyCanonical.v1");
public enum EsDailyFieldStatus { Present, NotObserved, NotAvailableAtCapture, NotCaptured, SourceFault }
public enum EsDailyNumericType { Int64, Decimal, Float32, Float64 }
public enum EsDailyStrategyCode { MorningBull, MorningBear, AfternoonBullFade, AfternoonBearExtension }
public enum EsDailyOperator { RegimeDiscovery = 1, MarketCondition = 2, TradeSelection = 3, OrderComposition = 4, RiskManagement = 5 }
public enum EsDailyExecutionStatus { Pending, Running, Evaluated, Failed, TimedOut, NotExecuted, Interrupted }
public enum EsDailyBusinessDecision { Eligible, NotEligible, NotApplicable, InputUnavailable, ConfigurationUnavailable, Selected, Composed, RiskApproved, BlockedByUpstream, NoDecision }
public enum EsDailyRecordingIdentity { Actor, Controller }
public enum EsDailyParticipation { ExcludedKnownNotApplicable, ExcludedKnownDisabled, ExcludedKnownNoCandidate, EligibleCandidate, PotentialContenderUnknown }
public enum EsDailyProfile { SnapshotDecision, StatefulSnapshotSequence, ApplicationLifecycle, FeedIntegration, SnapshotWorkflowResearchComparison }
public sealed record EsDailyFlag(bool Value);
/// <summary>Exact producer representation. DisplayText is diagnostic, never an economic input.</summary>
public sealed record EsDailyNumber(EsDailyNumericType NumericType, string Unit, string ProducerVersion,
    string? ExactText = null, string? BitsHex = null, string? DisplayText = null);
/// <summary>No readiness/eligibility checks occur during capture. Missing evidence is explicit.</summary>
public sealed record EsDailyField<T> where T : class
{
    public EsDailyFieldStatus Status { get; init; } = EsDailyFieldStatus.NotCaptured;
    public T? Value { get; init; }
    public EsDailySourceReceipt? SourceReceipt { get; init; }
    public string? Reason { get; init; }
    public EsDailySourceReceipt? KnownThroughWatermark { get; init; }
    public string? RawDiagnostic { get; init; }
    public static EsDailyField<T> Missing(string? reason = null) => new() { Reason = reason };
    public static EsDailyField<T> Present(T value, EsDailySourceReceipt? receipt = null) => new() { Status = EsDailyFieldStatus.Present, Value = value, SourceReceipt = receipt };
}
public sealed record EsDailyIdentity(EsDailySchema Schema, string Namespace, string EvaluationScopeId,
    Guid OriginalTriggerId, string EvaluationId, string SnapshotId, string GroupId,
    EsDailyStrategyCode StrategyCode, string Horizon, string BuilderVersion);
public sealed record EsDailyPolicyScalar(string Name, EsDailyField<EsDailyNumber> Value);
public sealed record EsDailyPolicyScalars { public ImmutableArray<EsDailyPolicyScalar> Items { get; init; } = []; }
public sealed record EsDailyWindowRoster { public ImmutableArray<EsDailyWindow> Items { get; init; } = []; }
public sealed record EsDailySessionRoster { public ImmutableArray<EsDailySessionSummary> Items { get; init; } = []; }
public sealed record EsDailyEconomicEventRoster { public ImmutableArray<EsDailyEconomicEvent> Items { get; init; } = []; }
public sealed record EsDailyManifestReference(string Kind, string Id, string ContentSha256, string? Locator = null);
public sealed record EsDailyManifestReferences { public ImmutableArray<EsDailyManifestReference> Items { get; init; } = []; }
public sealed record EsDailyResultReference(string DecisionId, string ContentSha256, EsDailyOperator Operator);
public sealed record EsDailyResultReferences { public ImmutableArray<EsDailyResultReference> Items { get; init; } = []; }
'''
body=[]
for name,props in sections.items():
 body.append('public sealed record EsDaily'+name+'\n{')
 for p,t in props.items():
  typ=t if t=='string' else 'EsDaily'+t
  body.append(f'    public EsDailyField<{typ}> {p[0].upper()+p[1:]} {{ get; init; }} = new();')
 body.append('}\n')
(out/'EsDailySnapshotFacts.cs').write_text(head+base+'\n'+'\n'.join(body),encoding='utf-8')
# Keep the exact public field catalog beside schema for adapter/consumer review.
Path(__file__).with_name('field-catalog.json').write_text(json.dumps({'schema':'EsDailySnapshotFieldCatalog.v1','sections':sections},indent=2)+'\n')


