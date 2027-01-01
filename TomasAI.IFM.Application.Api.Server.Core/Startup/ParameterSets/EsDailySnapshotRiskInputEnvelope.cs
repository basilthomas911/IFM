using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Explicit durable input version. Technical Guid identity is independent of the opaque strategy evaluation ID.</summary>
public sealed record EsDailySnapshotRiskInputEnvelope(string Schema,Guid TechnicalDecisionId,string EvaluationId,
 EsDailyStrategySnapshot Snapshot,ImmutableArray<EsDailyOperatorResult> ActualResults)
{
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
 public EsDailySnapshotProtectionProof? Protection{get;init;}
}
public static partial class EsDailySnapshotRiskInputCodec
{
 public const string Version="EsDailySnapshotRiskInput.v1";
 static readonly byte[] Prefix=Encoding.ASCII.GetBytes("IFM.ESDAILY.SNAPSHOT.RISK.v1\n");
 public static readonly EsDailyCanonicalLimits Limits=new(128,1_048_576,100_000);
 public const int MaximumEnvelopeBytes=EsDailySubmissionInputLimits.SnapshotEnvelopeMaximumBytes;
 public static bool IsSnapshot(ReadOnlySpan<byte> bytes)=>bytes.StartsWith(Prefix);
 public static byte[] Encode(EsDailySnapshotRiskInputEnvelope input){Validate(input);var json=JsonSerializer.SerializeToUtf8Bytes(input,EsDailySnapshotJson.CreateOptions());if(json.Length+Prefix.Length>MaximumEnvelopeBytes)throw new InvalidDataException("Snapshot risk envelope exceeds byte limit.");return [..Prefix,..json];}
 public static EsDailySnapshotRiskInputEnvelope Decode(byte[] bytes){if(bytes.Length>MaximumEnvelopeBytes||!IsSnapshot(bytes))throw new InvalidDataException("Unknown snapshot risk input version.");var input=JsonSerializer.Deserialize<EsDailySnapshotRiskInputEnvelope>(bytes.AsSpan(Prefix.Length),EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("Missing snapshot risk input.");Validate(input);return input;}
 public static void Validate(EsDailySnapshotRiskInputEnvelope input)
 {
  var s=input.Snapshot;var results=input.ActualResults;
  if(s?.Identity is null||results.IsDefault||results.Any(r=>r is null))throw new InvalidDataException("Missing snapshot risk input structure.");
  if(input.Schema!=Version||input.TechnicalDecisionId==Guid.Empty||input.EvaluationId!=s.Identity.EvaluationId||s.SnapshotHash is null||s.SnapshotHash!=EsDailySnapshotWire.Hash(s,Limits)||results.Length!=5||results.Select(r=>r.Operator).Distinct().Count()!=5||results.Any(r=>r.Identity!=s.Identity||r.SnapshotHash!=s.SnapshotHash||r.ExecutionStatus!=EsDailyExecutionStatus.Evaluated))throw new InvalidDataException("Snapshot risk input identity/result set conflict.");
  _=EsDailySnapshotWire.Serialize(s,Limits);
  for(var index=0;index<results.Length;index++){
   var r=results[index];if((int)r.Operator!=index+1||!EsDailyContractStructure.ValidateTerminalResult(r,Limits).IsEmpty||r.PreviousResults.Length!=index)throw new InvalidDataException("Complete ordered terminal five-stage results required.");
   var expected=r.Operator switch{EsDailyOperator.RegimeDiscovery or EsDailyOperator.MarketCondition=>EsDailyBusinessDecision.Eligible,EsDailyOperator.TradeSelection=>EsDailyBusinessDecision.Selected,EsDailyOperator.OrderComposition=>EsDailyBusinessDecision.Composed,EsDailyOperator.RiskManagement=>EsDailyBusinessDecision.RiskApproved,_=>throw new InvalidDataException("Unknown operator.")};if(r.BusinessDecision!=expected)throw new InvalidDataException("Actual positive five-stage result required.");
   for(var prior=0;prior<index;prior++){var p=results[prior];var reference=r.PreviousResults[prior];var hash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(p,EsDailySnapshotJson.CreateOptions())),Limits);if(reference.Operator!=p.Operator||reference.DecisionId!=p.DecisionId||reference.ContentSha256!=hash)throw new InvalidDataException("Broken canonical actual upstream result reference.");}
  }
  var selection=results.Single(r=>r.Operator==EsDailyOperator.TradeSelection);var candidate=EsDailyComposedCandidateCodec.Read(results.Single(r=>r.Operator==EsDailyOperator.OrderComposition));var proposal=EsDailySnapshotRiskProposalCodec.Read(results.Single(r=>r.Operator==EsDailyOperator.RiskManagement));
  if(!s.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var authorityNode))throw new InvalidDataException("Captured financial input absent.");
  var captured=EsDailyCapturedRiskAuthorityCodec.Read(authorityNode);
  if(EsDailyCapturedRiskAuthorityCodec.Hash(captured,Limits)!=proposal.CapturedAuthorityHash||captured.Namespace!=s.Identity.Namespace||captured.EvaluationScopeId!=s.Identity.EvaluationScopeId||captured.Contract!=candidate.Contract||captured.AccountAlias!=proposal.AccountAlias)throw new InvalidDataException("Captured financial input/proposal scope conflict.");
  if(selection.GroupEvidence is not{PolicyId:"RejectSimultaneous.v1"} group||!group.FinalSelected.SequenceEqual([s.Identity.StrategyCode])||!group.ConsumptionOutcomes.Any(o=>o.StrategyCode==s.Identity.StrategyCode&&o.Disposition=="Consumed"&&o.Receipt.Status==EsDailyFieldStatus.Present)||proposal.CandidateId!=candidate.CandidateId||proposal.ConfigurationHash!=candidate.ConfigurationHash||proposal.SuppliesFinancialAuthority)throw new InvalidDataException("Snapshot selection/composition/risk binding conflict.");
  if(input.Protection is not null)ValidateProtection(input);
 }
}

