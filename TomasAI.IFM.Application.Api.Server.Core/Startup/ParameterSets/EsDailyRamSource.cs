using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public enum EsDailyRamSourceKind { PreparedHistorical = 1, LiveNative = 2 }
/// <summary>Actual producer identity; never a native journal or financial receipt.</summary>
public sealed record EsDailyRamSourceIdentity(EsDailyRamSourceKind Kind, Guid RunId, Guid SourceEpoch, EsDailySessionEntityId Session)
{
 public void Validate() {
  if(!Enum.IsDefined(Kind)||RunId==Guid.Empty||SourceEpoch==Guid.Empty||Session.ScopeId!=RunId||string.IsNullOrWhiteSpace(Session.Contract)||string.IsNullOrWhiteSpace(Session.SourceLineage))
   throw new InvalidDataException("ES_DAILY.RAM_SOURCE.IDENTITY");
 }
}
public sealed record EsDailyRamObservation(EsDailyRamSourceIdentity Identity,long Sequence,EsDailyMonitoringFrame Frame,long AvailableNs)
{
 /// <summary>Actual calculation/Wave coordinate, distinct from contiguous monitor delivery order.</summary>
 public long CalculationSourceOrdinal {get;init;}=Sequence;
}
/// <summary>Mapped by actual execution producer, not guessed from notification time.</summary>
public sealed record EsDailyRamExecutionCut(Guid OperationId,Guid ExecutionId,long ExecutionSequence,long ExecutionNs,long FirstEligibleSequence);
public sealed record EsDailyRamOpeningState(Guid OperationId,long RetainedFromSequence,EsDailyRamExecutionCut? ExecutionCut,bool FillBound,long LastConsumedSequence);

/// <summary>Bounded RAM retention with one cursor from fill catch-up into ongoing protection.
/// No financial task, SQL, encoding, hashing or strategy replay runs here. Lifetime belongs to the
/// financial owner and must survive UI/strategy cancellation until real closure is verified.</summary>
public sealed class EsDailyRamSource
{
 readonly object gate=new();
 readonly EsDailyRamObservation?[] ring;
 readonly Dictionary<Guid,Opening> openings=new();
 readonly int maximumOwners;
 long first=1,last;
 string? fault;
 sealed class Opening(Guid id,long retainedFrom) {
  public Guid Id {get;}=id;
  public long RetainedFrom {get;}=retainedFrom;
  public EsDailyRamExecutionCut? Cut;
  public EsDailyRamExecutionCut? PendingCut;
  public Guid? BrokerOperationId;
  public bool Bound;
  public long Consumed;
 }
 public EsDailyRamSource(EsDailyRamSourceIdentity identity,int capacity,int maximumOwners=1) {
  ArgumentNullException.ThrowIfNull(identity);identity.Validate();
  if(capacity is <2 or >1000000||maximumOwners is <1 or >16)throw new ArgumentOutOfRangeException(nameof(capacity));
  Identity=identity;ring=new EsDailyRamObservation[capacity];this.maximumOwners=maximumOwners;
 }
 public EsDailyRamSourceIdentity Identity {get;}
 public int Capacity=>ring.Length;
 public int OpeningCount{get{lock(gate)return openings.Count;}}
 public string? Fault {get {lock(gate)return fault;}}
 public long LastSequence {get {lock(gate)return last;}}
 public long FirstRetainedSequence {get {lock(gate)return first;}}
 public int RetainedCount {get {lock(gate)return checked((int)(last-first+1));}}
 public EsDailyRamObservation? Current {get {lock(gate)return last==0?null:At(last);}}
 public void RequireHealthy(){lock(gate)if(fault is not null)throw new InvalidDataException(fault);}
 public void Publish(EsDailyRamObservation observation) {
  ArgumentNullException.ThrowIfNull(observation);
  lock(gate){
   if(fault is not null)throw new InvalidDataException(fault);
   var f=observation.Frame;
   if(observation.Identity!=Identity||observation.Sequence<=0||observation.CalculationSourceOrdinal<=0||observation.Sequence!=f.Ordinal||f.SourceEpoch!=Identity.SourceEpoch||f.Contract!=Identity.Session.Contract||f.Date!=Identity.Session.Date||f.EventNs<=0||observation.AvailableNs<f.EventNs||f.Price<=0||f.Price%.25m!=0||f.Size<=0)throw Fail("ES_DAILY.RAM_SOURCE.OBSERVATION_SCOPE");
   if(observation.Sequence<=last){if(observation.Sequence>=first&&At(observation.Sequence)==observation)return;throw Fail("ES_DAILY.RAM_SOURCE.CONFLICTING_OR_EXPIRED_DUPLICATE");}
   if(observation.Sequence!=last+1||last!=0&&(f.EventNs<At(last).Frame.EventNs||observation.AvailableNs<At(last).AvailableNs))throw Fail("ES_DAILY.RAM_SOURCE.GAP_OR_REORDER");
   if(last-first+1==ring.Length){
    foreach(var owner in openings.Values){var needed=owner.Bound?owner.Consumed+1:owner.RetainedFrom;if(needed<=first)throw Fail("ES_DAILY.RAM_SOURCE.RETENTION_OVERFLOW");}
    ring[Slot(first)]=null;first++;
   }
   ring[Slot(observation.Sequence)]=observation;last=observation.Sequence;
   foreach(var owner in openings.Values)
    if(owner.PendingCut is{} pending&&observation.Sequence>pending.ExecutionSequence&&f.EventNs>=pending.ExecutionNs)
     RecordExecutionCut(owner.Id,pending.ExecutionId,pending.ExecutionSequence,pending.ExecutionNs,observation.Sequence);
  }
 }
 /// <summary>Arm before order submission can execute. Duplicate identity preserves the same pin.</summary>
 public EsDailyRamOpeningState ArmOpening(Guid operationId) {
  lock(gate){
   if(fault is not null)throw new InvalidDataException(fault);
   if(operationId==Guid.Empty)throw new ArgumentException("Operation identity required",nameof(operationId));
   if(openings.TryGetValue(operationId,out var prior))return State(prior);
   if(openings.Count==maximumOwners)throw Fail("ES_DAILY.RAM_SOURCE.OWNER_CAPACITY");
   var value=new Opening(operationId,last);openings.Add(operationId,value);return State(value);
  }
 }
 /// <summary>Bind normal durable submission identity before external dispatch can become ambiguous.</summary>
 public void BindBrokerOperation(Guid operationId,Guid brokerOperationId) {
  lock(gate){
   var owner=Owner(operationId);
   if(brokerOperationId==Guid.Empty||owner.BrokerOperationId is{} prior&&prior!=brokerOperationId)throw Fail("ES_DAILY.RAM_SOURCE.BROKER_OPERATION_CHANGED");
   foreach(var other in openings.Values)if(other!=owner&&other.BrokerOperationId==brokerOperationId)throw Fail("ES_DAILY.RAM_SOURCE.BROKER_OPERATION_CONFLICT");
   owner.BrokerOperationId=brokerOperationId;
  }
 }
 public bool TryResolveBrokerOperation(Guid brokerOperationId,out Guid operationId) {
  lock(gate){foreach(var owner in openings.Values)if(owner.BrokerOperationId==brokerOperationId){operationId=owner.Id;return true;}operationId=Guid.Empty;return false;}
 }
 /// <summary>Called only by the actual matching/receipt owner under the qualified source order.
 /// Cut zero represents execution before the first monitoring observation; timestamp alone is not a resolver.</summary>
 public EsDailyRamExecutionCut RecordExecutionCut(Guid operationId,Guid executionId,long executionSequence,long executionNs,long firstEligibleSequence) {
  lock(gate){
   var owner=Owner(operationId);var cut=new EsDailyRamExecutionCut(operationId,executionId,executionSequence,executionNs,firstEligibleSequence);
   if(owner.Cut is{} prior){if(prior!=cut)throw Fail("ES_DAILY.RAM_SOURCE.EXECUTION_CUT_CHANGED");return prior;}
   if(executionId==Guid.Empty||executionNs<=0||executionSequence<owner.RetainedFrom||executionSequence<0||executionSequence>last||executionSequence>0&&executionSequence<first||firstEligibleSequence<Math.Max(1,executionSequence)||firstEligibleSequence>last+1||executionSequence>0&&executionNs<At(executionSequence).Frame.EventNs||firstEligibleSequence<=last&&At(firstEligibleSequence).Frame.EventNs<executionNs)throw Fail("ES_DAILY.RAM_SOURCE.EXACT_EXECUTION_CUT_REQUIRED");
   for(var sequence=executionSequence+1;sequence<firstEligibleSequence;sequence++)
    if(sequence<first||At(sequence).Frame.EventNs>=executionNs)throw Fail("ES_DAILY.RAM_SOURCE.SKIPPED_ELIGIBLE_OBSERVATION");
   foreach(var other in openings.Values)if(other!=owner&&other.Cut?.ExecutionId==executionId)throw Fail("ES_DAILY.RAM_SOURCE.EXECUTION_OWNER_CONFLICT");
   if(owner.PendingCut is{} p&&(p.ExecutionId!=executionId||p.ExecutionSequence!=executionSequence||p.ExecutionNs!=executionNs))throw Fail("ES_DAILY.RAM_SOURCE.EXECUTION_CUT_CHANGED");
   owner.Cut=cut;owner.PendingCut=null;return cut;
  }
 }
 public bool TryGetExecutionCut(Guid executionId,out EsDailyRamExecutionCut? cut) {
  lock(gate){foreach(var owner in openings.Values)if(owner.Cut?.ExecutionId==executionId){cut=owner.Cut;return true;}cut=null;return false;}
 }
 /// <summary>Known actual causal execution cut; wait only for a real eligible observation, never a guessed future price.</summary>
 public void RecordPendingExecutionCut(Guid operationId,Guid executionId,long executionSequence,long executionNs) {
  lock(gate){
   var owner=Owner(operationId);var pending=new EsDailyRamExecutionCut(operationId,executionId,executionSequence,executionNs,0);
   if(owner.Cut is{} cut){if(cut.ExecutionId!=executionId||cut.ExecutionSequence!=executionSequence||cut.ExecutionNs!=executionNs)throw Fail("ES_DAILY.RAM_SOURCE.EXECUTION_CUT_CHANGED");return;}
   if(owner.PendingCut is{} prior){if(prior!=pending)throw Fail("ES_DAILY.RAM_SOURCE.EXECUTION_CUT_CHANGED");return;}
   if(executionId==Guid.Empty||executionNs<=0||executionSequence<owner.RetainedFrom||executionSequence<0||executionSequence>last||executionSequence>0&&(executionSequence<first||At(executionSequence).Frame.EventNs>executionNs))throw Fail("ES_DAILY.RAM_SOURCE.EXACT_EXECUTION_CUT_REQUIRED");
   owner.PendingCut=pending;
   for(var sequence=executionSequence+1;sequence<=last;sequence++)
    if(At(sequence).Frame.EventNs>=executionNs){RecordExecutionCut(operationId,executionId,executionSequence,executionNs,sequence);break;}
  }
 }
 public bool IsPendingExecution(Guid executionId){lock(gate)return openings.Values.Any(x=>x.PendingCut?.ExecutionId==executionId);}
 public EsDailyRamOpeningState BindFill(Guid operationId,Guid executionId,long executionSequence,long executionNs,long firstEligibleSequence) {
  lock(gate){
   var owner=Owner(operationId);var expected=new EsDailyRamExecutionCut(operationId,executionId,executionSequence,executionNs,firstEligibleSequence);
   if(owner.Cut!=expected)throw Fail("ES_DAILY.RAM_SOURCE.RECORDED_EXECUTION_CUT_REQUIRED");
   if(!owner.Bound){if(firstEligibleSequence<first)throw Fail("ES_DAILY.RAM_SOURCE.FILL_INTERVAL_EXPIRED");owner.Consumed=firstEligibleSequence-1;owner.Bound=true;}
   return State(owner);
  }
 }
 /// <summary>Catch-up and current observations share an atomic watermark/cursor. Callback is
 /// synchronous in-memory policy work only; perform financial awaits after this method returns.</summary>
 public long Consume(Guid operationId,Action<EsDailyRamObservation> consume) {
  ArgumentNullException.ThrowIfNull(consume);
  lock(gate){
   var owner=Owner(operationId);if(!owner.Bound)throw new InvalidOperationException("ES_DAILY.RAM_SOURCE.FILL_NOT_BOUND");
   var watermark=last;if(owner.Consumed+1<first)throw Fail("ES_DAILY.RAM_SOURCE.CONSUMER_INTERVAL_EXPIRED");
   while(owner.Consumed<watermark){var observation=At(owner.Consumed+1);try{consume(observation);}catch{fault??="ES_DAILY.RAM_SOURCE.CONSUMER_FAILED";throw;}owner.Consumed=observation.Sequence;}
   return owner.Consumed;
  }
 }
 public bool TryGet(long sequence,out EsDailyRamObservation? observation){lock(gate){observation=sequence>=first&&sequence<=last?At(sequence):null;return observation is not null;}}
 /// <summary>Material admission lookup in retained RAM only; no source/monitor per-row scan.</summary>
 public bool TryGetCalculation(long calculationOrdinal,long eventNs,out EsDailyRamObservation? observation){
  lock(gate){for(var sequence=last;sequence>=first;sequence--){var item=At(sequence);if(item.CalculationSourceOrdinal==calculationOrdinal&&item.Frame.EventNs==eventNs){observation=item;return true;}}observation=null;return false;}
 }
 public EsDailyRamOpeningState GetOpeningState(Guid operationId){lock(gate)return State(Owner(operationId));}
 /// <summary>Only the normal submission caller supplies this definitive receipt. A timeout,
 /// exception, unknown outcome or observed execution can never release the retained interval.</summary>
 public bool TryReleaseDefinitiveNonDispatch(Guid operationId,TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult receipt) {
  ArgumentNullException.ThrowIfNull(receipt);
  lock(gate){
   if(receipt.Outcome is not ("Rejected" or "Refused" or "BusyDropped"))return false;
   if(!openings.TryGetValue(operationId,out var owner))return false;
   if(owner.Cut is not null||owner.PendingCut is not null||owner.Bound)return false;
   if(receipt.IntentId!=Guid.Empty&&owner.BrokerOperationId!=receipt.IntentId)throw Fail("ES_DAILY.RAM_SOURCE.NONDISPATCH_RECEIPT_CONFLICT");
   openings.Remove(operationId);return true;
  }
 }
 public bool TryReleaseCancelledOpening(Guid operationId,Guid brokerOperationId,long previousOwnerEpoch,Guid grantId,
  TomasAI.IFM.Application.TradeBroker.Contracts.BrokerSubmissionRecovery recovered,TomasAI.IFM.Application.TradeBroker.Contracts.BrokerSubmissionOwnership owner,bool normalOwnerReady) {
  lock(gate){
   if(!openings.TryGetValue(operationId,out var pending)||pending.BrokerOperationId!=brokerOperationId||pending.Cut is not null||pending.PendingCut is not null||pending.Bound)return false;
   if(!EsDailyRamCancellationRecovery.CanRelease(recovered,owner,previousOwnerEpoch,grantId,operationId,brokerOperationId,normalOwnerReady))return false;
   openings.Remove(operationId);return true;
  }
 }
 /// <summary>Caller is the normal financial owner, after actual flat/drained/joined closure only.</summary>
 public void ReleaseAfterFinancialClosure(Guid operationId){lock(gate)if(!openings.Remove(operationId))throw new InvalidOperationException("ES_DAILY.RAM_SOURCE.OWNER_NOT_ARMED");}
 Opening Owner(Guid id)=>openings.TryGetValue(id,out var value)?value:throw Fail("ES_DAILY.RAM_SOURCE.OWNER_NOT_ARMED");
 EsDailyRamObservation At(long sequence)=>ring[Slot(sequence)] is{} value&&value.Sequence==sequence?value:throw Fail("ES_DAILY.RAM_SOURCE.RETAINED_INTERVAL_GAP");
 int Slot(long sequence)=>(int)((sequence-1)%ring.Length);
 InvalidDataException Fail(string reason){fault??=reason;return new InvalidDataException(reason);}
 static EsDailyRamOpeningState State(Opening value)=>new(value.Id,value.RetainedFrom,value.Cut,value.Bound,value.Consumed);
}
