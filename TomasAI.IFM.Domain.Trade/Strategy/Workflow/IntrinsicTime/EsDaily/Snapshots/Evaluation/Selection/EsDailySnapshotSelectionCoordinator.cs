using System.Collections.Immutable;
using System.Text.Json;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;

/// <summary>Bounded volatile group coordination. No durable executable work or financial authority.</summary>
public sealed class EsDailySnapshotSelectionCoordinator(TimeProvider time,Func<EsDailyStrategySnapshot,DateTimeOffset> physicalDeadline,
 EsDailyCanonicalLimits limits,int maxGroups,int maxClaims):IEsDailySnapshotSelectionBinding,IDisposable
{
 readonly object gate=new();
 readonly Dictionary<string,Group> groups=new(StringComparer.Ordinal);
 readonly Dictionary<string,Claim> claims=new(StringComparer.Ordinal);
 bool disposed;
 sealed record Claim(string Owner,string Disposition,EsDailySourceReceipt Receipt);
 sealed record Participant(EsDailyStrategySnapshot Snapshot,EsDailyEconomicAssessment? Economic,ImmutableArray<EsDailyOperatorResult> Prior,EsDailySelectionCandidateAssessment Assessment,ImmutableDictionary<string,string> Context,string? Opportunity,long StartedNs);
 sealed class Group(DateTimeOffset deadline,long started,TimeSpan duration){public DateTimeOffset Deadline{get;}=deadline;public long Started{get;}=started;public TimeSpan Duration{get;}=duration;public Dictionary<EsDailyStrategyCode,Participant> Peers{get;}=[];public TaskCompletionSource<EsDailySelectionGroupEvidence> Completion{get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);public Dictionary<EsDailyStrategyCode,EsDailyOperatorResult> Results{get;}=[];public bool ContextConflict;public CancellationTokenSource Timer{get;}=new();}

 public async ValueTask<EsDailyOperatorResult> ResolveAsync(EsDailyStrategySnapshot snapshot,EsDailyEconomicAssessment? assessment,ImmutableArray<EsDailyOperatorResult> priorResults,CancellationToken cancellationToken)
 {
  if(maxGroups<1||maxClaims<1)throw new InvalidOperationException("Explicit positive group/claim bounds required.");
  var participant=Prepare(snapshot,assessment,priorResults);var registration=Register(participant);var group=registration.Group;
  if(registration.Start)_=ExpireAsync(group,snapshot.Identity.GroupId);
  var evidence=await group.Completion.Task.WaitAsync(cancellationToken);
  lock(gate){
   if(group.Results.TryGetValue(snapshot.Identity.StrategyCode,out var existing))return existing;
   var result=Result(participant,evidence);group.Results.Add(snapshot.Identity.StrategyCode,result);return result;
  }
 }
 public ValueTask ObserveTerminalAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualPrefix,CancellationToken cancellationToken)
 {
  cancellationToken.ThrowIfCancellationRequested();
  if(maxGroups<1||maxClaims<1)throw new InvalidOperationException("Explicit positive group/claim bounds required.");
  var participant=Prepare(snapshot,null,actualPrefix,terminalPrefix:true);var registration=Register(participant);
  if(registration.Start)_=ExpireAsync(registration.Group,snapshot.Identity.GroupId);
  return ValueTask.CompletedTask;
 }
 public ValueTask ObserveWorkflowFailureAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualPrefix,EsDailySnapshotObserverFailure failure,CancellationToken cancellationToken)
 {
  cancellationToken.ThrowIfCancellationRequested();
  if(maxGroups<1||maxClaims<1)throw new InvalidOperationException("Explicit positive group/claim bounds required.");
  var participant=Prepare(snapshot,null,actualPrefix,terminalPrefix:true,workflowFailure:failure);var registration=Register(participant);
  if(registration.Start)_=ExpireAsync(registration.Group,snapshot.Identity.GroupId);
  return ValueTask.CompletedTask;
 }
 (Group Group,bool Start) Register(Participant participant)
 {
  var snapshot=participant.Snapshot;Group group;bool start=false;
  lock(gate){
   ObjectDisposedException.ThrowIf(disposed,this);
   if(!groups.TryGetValue(snapshot.Identity.GroupId,out group!)){
    if(groups.Count>=maxGroups){var retired=groups.FirstOrDefault(x=>x.Value.Completion.Task.IsCompleted);if(retired.Value is null)throw new InvalidOperationException("ES_DAILY.GROUP_CAPACITY");groups.Remove(retired.Key);retired.Value.Timer.Dispose();}
    var deadline=physicalDeadline(snapshot);group=new(deadline,time.GetTimestamp(),deadline-time.GetUtcNow());groups.Add(snapshot.Identity.GroupId,group);start=true;
   }
   if(group.Peers.TryGetValue(snapshot.Identity.StrategyCode,out var old)){
    if(old.Assessment.ContentHash!=participant.Assessment.ContentHash){if(group.Completion.Task.IsCompleted)throw new InvalidOperationException("ES_DAILY.LATE_ASSESSMENT_CONFLICT");group.ContextConflict=true;throw new InvalidOperationException("ES_DAILY.ASSESSMENT_CONFLICT");}
   }else if(!group.Completion.Task.IsCompleted)group.Peers.Add(snapshot.Identity.StrategyCode,participant);
   // A legitimately late target observes frozen evidence; it cannot rewrite the resolved roster.
   if(group.Peers.Values.SelectMany(x=>x.Context).GroupBy(x=>x.Key,StringComparer.Ordinal).Any(g=>g.Select(x=>x.Value).Distinct(StringComparer.Ordinal).Count()>1))group.ContextConflict=true;
   // Every received assessment is terminal and immutable. Unknown remains unknown; only an absent peer can still arrive.
   if(group.Peers.Count==4||time.GetElapsedTime(group.Started)>=group.Duration)Complete(group,snapshot.Identity.GroupId);
  }
  return(group,start);
 }
 async Task ExpireAsync(Group group,string id){try{var remaining=group.Duration-time.GetElapsedTime(group.Started);if(remaining>TimeSpan.Zero)await Task.Delay(remaining,time,group.Timer.Token);lock(gate)if(!group.Completion.Task.IsCompleted)Complete(group,id);}catch(OperationCanceledException){}catch(Exception error){group.Completion.TrySetException(error);}}

 Participant Prepare(EsDailyStrategySnapshot s,EsDailyEconomicAssessment? economic,ImmutableArray<EsDailyOperatorResult> prior,bool terminalPrefix=false,EsDailySnapshotObserverFailure? workflowFailure=null)
 {
  var startedNs=Ns(time.GetUtcNow());
  var invalid=EsDailyContractStructure.ValidateSnapshot(s,limits);if(!invalid.IsEmpty)throw new InvalidDataException(string.Join(";",invalid));
  if(s.SnapshotHash!=EsDailySnapshotWire.Hash(s,limits))throw new InvalidDataException("ES_DAILY.SNAPSHOT_HASH_CONFLICT");
  foreach(var r in prior)if(r.Identity!=s.Identity||r.SnapshotHash!=s.SnapshotHash||!EsDailyContractStructure.ValidateTerminalResult(r,limits).IsEmpty)throw new InvalidDataException("ES_DAILY.PRIOR_RESULT_CONFLICT");
  if(prior.Length<1||prior.Length>2||(!terminalPrefix&&prior.Length!=2)||prior[0].Operator!=EsDailyOperator.RegimeDiscovery||prior.Length==2&&prior[1].Operator!=EsDailyOperator.MarketCondition)throw new InvalidDataException("Actual ordered Regime/Market prefix required.");
  if(prior.Length==2){var regimeReference=Reference(prior[0]);if(!prior[1].PreviousResults.Contains(regimeReference))throw new InvalidDataException("Market result must reference the actual immutable Regime result and hash.");}
  if(workflowFailure is not null&&(workflowFailure.Identity!=s.Identity||workflowFailure.Operator!=prior[^1].Operator||workflowFailure.Boundary!="After"||string.IsNullOrWhiteSpace(workflowFailure.Category)))throw new InvalidDataException("Actual workflow observer failure must match its retained prefix boundary.");
  if(terminalPrefix&&(prior.Take(prior.Length-1).Any(r=>r.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||r.BusinessDecision!=EsDailyBusinessDecision.Eligible)||workflowFailure is null&&prior[^1] is{ExecutionStatus:EsDailyExecutionStatus.Evaluated,BusinessDecision:EsDailyBusinessDecision.Eligible}))throw new InvalidDataException("Terminal registration requires an actual first-stop prefix, not a positive or skipped stage.");
  var decisive=workflowFailure is null?prior.FirstOrDefault(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision is EsDailyBusinessDecision.NotApplicable or EsDailyBusinessDecision.NotEligible):null;
  var upstream=workflowFailure is null&&prior.All(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision==EsDailyBusinessDecision.Eligible);
  var participation=decisive is not null?(decisive.ReasonCode=="RD.TARGET_DISABLED"?EsDailyParticipation.ExcludedKnownDisabled:decisive.BusinessDecision==EsDailyBusinessDecision.NotApplicable?EsDailyParticipation.ExcludedKnownNotApplicable:EsDailyParticipation.ExcludedKnownNoCandidate):upstream&&economic?.Candidate==true?EsDailyParticipation.EligibleCandidate:upstream&&economic?.Candidate==false?EsDailyParticipation.ExcludedKnownNoCandidate:EsDailyParticipation.PotentialContenderUnknown;
  var reason=workflowFailure is not null?"PIPELINE.WORKFLOW_BOUNDARY_FAILURE":decisive?.ReasonCode??economic?.ReasonCode??"TS.UPSTREAM_UNAVAILABLE";var explanation=workflowFailure?.Explanation??decisive?.Explanation??economic?.Explanation??"An actual upstream result leaves this target's participation unknown.";
  var refs=prior.Select(Reference).ToImmutableArray();var proof=decisive is null?new EsDailyField<EsDailySourceReceipt>():EsDailyField<EsDailySourceReceipt>.Present(new(){EventId=EsDailyField<string>.Present(decisive.DecisionId),PayloadSha256=EsDailyField<string>.Present(Reference(decisive).ContentSha256)});
  var checks=prior.SelectMany(r=>r.Checks).ToImmutableArray();if(economic is {} assessment&&!assessment.Checks.IsDefault)checks=checks.AddRange(assessment.Checks);if(economic?.NativeEntry is {} entry)checks=checks.Add(new(EsDailySelectedNativeEntryCodec.CheckCode,"Performed","Exact native source entry selected provisionally by the strategy economic operator.",EsDailySelectedNativeEntryCodec.Write(entry),new EsDailyCanonicalValue.String("ActualSameOrdinalNativeEntry"),[]));
  var candidate=new EsDailySelectionCandidateAssessment(new("SelectionCandidateAssessment"),Guid.NewGuid().ToString("D"),"",s.Identity,s.SnapshotHash!,participation,reason,explanation,checks,refs,proof,s.PriorContext.Value??new());
  // Assessment identity is deterministic evidence, not a new trading opportunity on a retry.
  candidate=candidate with{AssessmentId=s.Identity.EvaluationId+":candidate"};candidate=candidate with{ContentHash=Hash(candidate)};
  string? Text<T>(EsDailyField<T>? f)where T:class=>f is {Status:EsDailyFieldStatus.Present,Value:not null}?JsonSerializer.Serialize(f.Value,EsDailySnapshotJson.CreateOptions()):null;
  var context=new Dictionary<string,string?>{{"Namespace",s.Identity.Namespace},{"Scope",s.Identity.EvaluationScopeId},{"Trigger",s.Identity.OriginalTriggerId.ToString("D")},{"SourceEpoch",Text(s.ObservationCut.Value?.SourceEpoch)},{"SourceOrdinal",Text(s.ObservationCut.Value?.SourceOrdinal)},{"Signal",Text(s.ObservationCut.Value?.SignalCreatedNs)},{"Contract",Text(s.InstrumentSession.Value?.Contract)},{"Date",Text(s.InstrumentSession.Value?.ValueDate)}}.Where(x=>x.Value is not null).ToImmutableDictionary(x=>x.Key,x=>x.Value!,StringComparer.Ordinal);
  return new(s,economic,prior,candidate,context,upstream?EsDailySnapshotStages.OpportunityKey(s,limits):null,startedNs);
 }

 void Complete(Group group,string id)
 {
  if(group.Completion.Task.IsCompleted)return;
  var peers=group.Peers.Values.OrderBy(x=>x.Snapshot.Identity.StrategyCode).ToArray();var first=peers[0].Snapshot.Identity;
  var eligible=peers.Where(x=>x.Assessment.Participation==EsDailyParticipation.EligibleCandidate).ToArray();
  var unknown=Enum.GetValues<EsDailyStrategyCode>().Where(t=>!group.Peers.ContainsKey(t)||group.Peers[t].Assessment.Participation==EsDailyParticipation.PotentialContenderUnknown).ToImmutableArray();
  var outcomes=ImmutableArray.CreateBuilder<EsDailyConsumptionOutcome>();
  string outcome=group.ContextConflict?"ES_DAILY.GROUP_CONTEXT_CONFLICT":unknown.Length>0?"ES_DAILY.SELECTION_GROUP_UNAVAILABLE":eligible.Length>1?"ES_DAILY.SIMULTANEOUS_CONFLICT":eligible.Length==0?"ES_DAILY.NO_CANDIDATE":"ES_DAILY.SOLE_CANDIDATE";
  EsDailyStrategyCode? proposed=outcome=="ES_DAILY.SOLE_CANDIDATE"?eligible[0].Snapshot.Identity.StrategyCode:null;ImmutableArray<EsDailyStrategyCode> selected=[];
  foreach(var p in peers.Where(p=>p.Economic?.Disposition is EsDailyOpportunityDisposition.ExcludedClosed or EsDailyOpportunityDisposition.MissedClosed))if(p.Opportunity is not null)outcomes.Add(Mark(p,"Closed",id));
  if(proposed is not null){var winner=eligible[0];if(winner.Opportunity is null)outcome="ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE";else{var claim=Mark(winner,"Consumed",id);outcomes.Add(claim);if(claim.Disposition=="Consumed")selected=[proposed.Value];else outcome=claim.Disposition=="CapacityUnavailable"?"ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE":"ES_DAILY.OPPORTUNITY_CONSUMED";}}
  else foreach(var p in eligible)if(p.Opportunity is not null)outcomes.Add(Mark(p,"Closed",id));
  var sourceContext=peers.SelectMany(p=>p.Context).GroupBy(p=>p.Key,StringComparer.Ordinal).ToImmutableDictionary(g=>g.Key,g=>g.First().Value,StringComparer.Ordinal);
  var evidence=new EsDailySelectionGroupEvidence{GroupId=id,ContentHash="",Namespace=first.Namespace,EvaluationScopeId=first.EvaluationScopeId,OriginalTriggerId=first.OriginalTriggerId,Assessments=peers.Select(p=>p.Assessment).ToImmutableArray(),Eligible=eligible.Select(p=>p.Snapshot.Identity.StrategyCode).ToImmutableArray(),Unknown=unknown,ProposedWinner=proposed,ConsumptionOutcomes=outcomes.ToImmutable(),FinalSelected=selected,OutcomeCode=outcome,DeadlineNs=Number(Ns(group.Deadline)),SourceContext=EsDailyField<EsDailySourceReceipt>.Present(new(){SourceId=EsDailyField<string>.Present("ProcessLocalSelectionGroup"),PayloadSha256=EsDailyField<string>.Present(Hash(sourceContext))})};
  evidence=evidence with{ContentHash=Hash(evidence)};group.Timer.Cancel();group.Completion.TrySetResult(evidence);
 }
 EsDailyConsumptionOutcome Mark(Participant p,string disposition,string group)
 {
  var key=p.Opportunity!;
  if(claims.TryGetValue(key,out var existing))return new(p.Snapshot.Identity.StrategyCode,key,"Already"+existing.Disposition,EsDailyField<EsDailySourceReceipt>.Present(existing.Receipt));
  if(claims.Count>=maxClaims)return new(p.Snapshot.Identity.StrategyCode,key,"CapacityUnavailable",new(){Status=EsDailyFieldStatus.NotAvailableAtCapture,Reason="Bounded volatile claim owner is full; existing claims are never evicted to reopen entries."});
  var receipt=new EsDailySourceReceipt{SourceId=EsDailyField<string>.Present("ProcessLocalOpportunityOwner"),SourceVersion=EsDailyField<string>.Present("EsDailyVolatileClaim.v1"),EventId=EsDailyField<string>.Present(Guid.NewGuid().ToString("D")),StreamId=EsDailyField<string>.Present(key),AvailableNs=Number(Ns(time.GetUtcNow())),PayloadSha256=EsDailyField<string>.Present(Hash(new{key,group,disposition}))};
  claims.Add(key,new(group,disposition,receipt));return new(p.Snapshot.Identity.StrategyCode,key,disposition,EsDailyField<EsDailySourceReceipt>.Present(receipt));
 }
 public void HydrateCommittedConsumption(string opportunityKey,EsDailySourceReceipt receipt)
 {
  if(string.IsNullOrEmpty(opportunityKey)||receipt.EventId.Status!=EsDailyFieldStatus.Present||string.IsNullOrEmpty(receipt.EventId.Value)||receipt.LogId.Status!=EsDailyFieldStatus.Present||receipt.LogId.Value?.NumericType!=EsDailyNumericType.Int64||!long.TryParse(receipt.LogId.Value.ExactText,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var logId)||logId<=0)throw new ArgumentException("Actual committed consumption event identity and positive log position required.");
  lock(gate){ObjectDisposedException.ThrowIf(disposed,this);if(claims.TryGetValue(opportunityKey,out var old)){if(old.Receipt!=receipt)throw new InvalidOperationException("ES_DAILY.COMMITTED_CONSUMPTION_CONFLICT");return;}if(claims.Count>=maxClaims)throw new InvalidOperationException("ES_DAILY.CLAIM_CAPACITY");claims.Add(opportunityKey,new("CommittedEvidenceOnly","Consumed",receipt));}
 }
 public void Dispose(){Group[] pending;lock(gate){if(disposed)return;disposed=true;pending=groups.Values.ToArray();groups.Clear();claims.Clear();}foreach(var group in pending){group.Timer.Cancel();group.Completion.TrySetCanceled();group.Timer.Dispose();}}
 EsDailyOperatorResult Result(Participant p,EsDailySelectionGroupEvidence group)
 {
  var upstream=p.Prior.All(r=>r.ExecutionStatus==EsDailyExecutionStatus.Evaluated&&r.BusinessDecision==EsDailyBusinessDecision.Eligible);
  var selected=group.FinalSelected.Contains(p.Snapshot.Identity.StrategyCode);var unavailable=group.OutcomeCode is "ES_DAILY.SELECTION_GROUP_UNAVAILABLE" or "ES_DAILY.GROUP_CONTEXT_CONFLICT" or "ES_DAILY.OPPORTUNITY_CONTEXT_UNAVAILABLE" or "ES_DAILY.CLAIM_CAPACITY_UNAVAILABLE";
  var decision=!upstream?EsDailyBusinessDecision.BlockedByUpstream:selected?EsDailyBusinessDecision.Selected:p.Economic?.Candidate is null||unavailable?EsDailyBusinessDecision.InputUnavailable:EsDailyBusinessDecision.NotEligible;
  var reason=!upstream?"TS.BLOCKED_BY_UPSTREAM":p.Economic?.Candidate==false?p.Economic.ReasonCode:group.OutcomeCode;
  var claim=string.Join(", ",group.ConsumptionOutcomes.Where(c=>c.StrategyCode==p.Snapshot.Identity.StrategyCode).Select(c=>c.Disposition));
  var text=!upstream?$"{EsDailyDecisionExplanation.Scope(p.Snapshot)} selection not executed. Prior operator {p.Prior.LastOrDefault()?.Operator} returned {p.Prior.LastOrDefault()?.BusinessDecision}; Regime Discovery and Market Condition must both be Eligible.":p.Economic?.Candidate==false?p.Economic.Explanation:EsDailyDecisionExplanation.Selection(p.Snapshot,group.OutcomeCode,selected,group.Eligible,group.Unknown,string.IsNullOrEmpty(claim)?"NotAttempted":claim,p.Economic?.NativeEntry?.Ordinal,p.Economic?.NativeEntry?.Price);
  var finished=Ns(time.GetUtcNow());
  ImmutableArray<EsDailyCheck> resultChecks=[new(reason,"Performed",text,new EsDailyCanonicalValue.String(group.OutcomeCode),new EsDailyCanonicalValue.String("SoleCandidateAndActualOneShotClaim"),[])];var validity=p.Prior[1].Checks.Where(c=>c.RuleCode==EsDailyOperatorValidityCodec.CheckCode).ToArray();if(validity.Length==1)resultChecks=resultChecks.Add(validity[0]);
  return new(){DecisionId=Guid.NewGuid().ToString("D"),Identity=p.Snapshot.Identity,SnapshotHash=p.Snapshot.SnapshotHash!,Operator=EsDailyOperator.TradeSelection,ExecutionStatus=EsDailyExecutionStatus.Evaluated,BusinessDecision=decision,RecordingIdentity=EsDailyRecordingIdentity.Actor,EvaluatorVersion="EsDailySnapshotSelectionCoordinator.v1",ReasonCode=reason,Explanation=text,PreviousResults=p.Prior.Select(Reference).ToImmutableArray(),CandidateAssessment=p.Assessment,GroupEvidence=group,Checks=resultChecks,StartedNs=Number(p.StartedNs),FinishedNs=Number(finished),EvaluatedNs=Number(finished),ClockDomain="PhysicalUtc"};
 }
 EsDailyResultReference Reference(EsDailyOperatorResult result)=>new(result.DecisionId,Hash(result),result.Operator);
 string Hash<T>(T value){var node=(EsDailyCanonicalValue.Map)EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(value,EsDailySnapshotJson.CreateOptions()));return EsDailyCanonical.Hash(node with{Entries=node.Entries.Where(e=>e.Key!="contentHash").ToImmutableArray()},limits);}
 static long Ns(DateTimeOffset at)=>checked((at.UtcTicks-DateTime.UnixEpoch.Ticks)*100);
 static EsDailyField<EsDailyNumber> Number(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","PhysicalUtc",ExactText:n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}

