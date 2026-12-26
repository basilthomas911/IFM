using System.Collections.Immutable;
using System.Text.Json;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class GroupVerificationTests
{
 static EsDailyOperatorResult[] Group(string fault="")
 {
  var rows=Enum.GetValues<EsDailyStrategyCode>().Select(s=>OpeningVerifierTests.Expected(OpeningVerifierTests.Snapshot(s))[2]).ToArray();var id=rows[0].Identity;
  var g=new EsDailySelectionGroupEvidence{GroupId=id.GroupId,Namespace=id.Namespace,EvaluationScopeId=id.EvaluationScopeId,OriginalTriggerId=id.OriginalTriggerId,ContentHash="",OutcomeCode="ES_DAILY.SOLE_CANDIDATE",Eligible=[EsDailyStrategyCode.MorningBull],FinalSelected=[EsDailyStrategyCode.MorningBull],ProposedWinner=EsDailyStrategyCode.MorningBull,Assessments=rows.Select(r=>new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment"),r.DecisionId,"",r.Identity,r.SnapshotHash,EsDailyParticipation.ExcludedKnownNotApplicable,"fixture","Controlled verifier only",[],[],new(),new())).ToImmutableArray(),ConsumptionOutcomes=[new(EsDailyStrategyCode.MorningBull,"opportunity","Consumed",EsDailyField<EsDailySourceReceipt>.Present(new()))]};
  g=fault switch{"unknown"=>g with{Unknown=[EsDailyStrategyCode.MorningBear]},"otherWinner"=>g with{FinalSelected=[EsDailyStrategyCode.MorningBear]},"noClaim"=>g with{ConsumptionOutcomes=[]},"missingPeer"=>g with{Assessments=g.Assessments[..3]},_=>g};
  var node=JsonSerializer.SerializeToNode(g,EsDailySnapshotJson.CreateOptions())!.AsObject();node.Remove("contentHash");g=g with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(node)),new(128,1048576,100000))};if(fault=="hash")g=g with{ContentHash=new string('f',64)};
  return rows.Select(r=>r with{GroupEvidence=g}).ToArray();
 }
 static List<string> Verify(string fault){var errors=new List<string>();OpeningVerifier.VerifyGroup(Group(fault),(yes,code)=>{if(!yes)errors.Add(code);});return errors;}
 [Fact] public void CanonicalFixedRosterSoleWinnerAndActualClaimAccepted()=>Assert.Empty(Verify(""));
 [Theory][InlineData("unknown")][InlineData("otherWinner")][InlineData("noClaim")][InlineData("missingPeer")][InlineData("hash")]
 public void GroupUnknownsMissingClaimOrTamperedEvidenceReject(string fault)=>Assert.NotEmpty(Verify(fault));
}
