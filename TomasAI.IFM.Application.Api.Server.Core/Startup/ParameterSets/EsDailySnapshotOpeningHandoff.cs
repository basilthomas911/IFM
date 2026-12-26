using System.Collections.Immutable;
using MessagePack;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Model;
using TomasAI.IFM.Domain.Portfolio.Shared.Execution.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
public interface IEsDailySnapshotOpeningPreparation
{
 bool TryPrepare(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualResults,out EsDailySnapshotRiskInputEnvelope? request,out string reason);
}
public sealed record EsDailySnapshotOpeningReceipt(string EvaluationId,string SnapshotHash,string RequestHash,string Disposition,ImmutableArray<byte> PreparedRequest,EsDailySubmissionResult? OwnerReceipt,string? TechnicalReason=null,EsDailySnapshotProtectionProof? Protection=null)
{
 public EsDailySnapshotOpeningReceipt(string evaluationId,string snapshotHash,string requestHash,string disposition,ImmutableArray<byte> preparedRequest,EsDailySubmissionResult? ownerReceipt):this(evaluationId,snapshotHash,requestHash,disposition,preparedRequest,ownerReceipt,null,null){}
}
/// <summary>Before the real single actor reserves capacity or allocates business identities.</summary>
public sealed class EsDailySnapshotOpeningHandoff:IEsDailySnapshotPostDecisionHandoff
{
 readonly IEsDailySnapshotOpeningPreparation preparation;
 readonly EsDailyHandoffCapability policy;
 readonly Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch;
 readonly IEsDailySnapshotProtectionAdmission? protection;
 readonly Action<EsDailySnapshotOpeningReceipt> observe;
 readonly int maximumItems;readonly long maximumBytes;
 readonly object gate=new();
 readonly Dictionary<string,EsDailySnapshotOpeningReceipt> collected=new(StringComparer.Ordinal);
 long heldBytes;int activePreparation;
 public EsDailySnapshotOpeningHandoff(IEsDailySnapshotOpeningPreparation preparation,EsDailyHandoffCapability policy,int maximumItems,long maximumBytes,Action<EsDailySnapshotOpeningReceipt> observe,Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch=null):this(preparation,policy,maximumItems,maximumBytes,observe,dispatch,null){}
 public EsDailySnapshotOpeningHandoff(IEsDailySnapshotOpeningPreparation preparation,EsDailyHandoffCapability policy,int maximumItems,long maximumBytes,Action<EsDailySnapshotOpeningReceipt> observe,Func<EsDailySnapshotRiskInputEnvelope,CancellationToken,ValueTask<EsDailySubmissionResult>>? dispatch,IEsDailySnapshotProtectionAdmission? protection)
 {
  if(maximumItems<=0||maximumBytes<=0)throw new ArgumentOutOfRangeException(nameof(maximumItems));
  ArgumentNullException.ThrowIfNull(preparation);ArgumentNullException.ThrowIfNull(policy);ArgumentNullException.ThrowIfNull(observe);ArgumentException.ThrowIfNullOrWhiteSpace(policy.ProfileId);
  if(policy.AllowFinancialCommit!=(dispatch is not null))throw new ArgumentException("Financial permission and executor must agree; collectors cannot retain an executor.");
  this.preparation=preparation;this.policy=policy;this.maximumItems=maximumItems;this.maximumBytes=maximumBytes;this.observe=observe;this.dispatch=dispatch;this.protection=protection;
 }
 public ImmutableArray<EsDailySnapshotOpeningReceipt> Collected{get{lock(gate)return collected.Values.ToImmutableArray();}}
 public async ValueTask DispatchAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> actualResults,CancellationToken token)
 {
  // SinglePreparation.v1: no wait queue and no concurrent pre-serialization buffers.
  if(Interlocked.CompareExchange(ref activePreparation,1,0)!=0)throw new InvalidOperationException("Opening handoff is busy; no strategy retry is queued.");
  try{await DispatchCoreAsync(snapshot,actualResults,token).ConfigureAwait(false);}
  finally{Volatile.Write(ref activePreparation,0);}
 }
 async ValueTask DispatchCoreAsync(EsDailyStrategySnapshot snapshot,ImmutableArray<EsDailyOperatorResult> results,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();
  if(results.Length!=5||results.Select(r=>r.Operator).Distinct().Count()!=5||results.Any(r=>r.Identity!=snapshot.Identity||r.SnapshotHash!=snapshot.SnapshotHash)
   ||results.Single(r=>r.Operator==EsDailyOperator.RiskManagement) is not{ExecutionStatus:EsDailyExecutionStatus.Evaluated,BusinessDecision:EsDailyBusinessDecision.RiskApproved})
   throw new InvalidDataException("Five actual snapshot decisions ending in RiskApproved are required.");
  if(!preparation.TryPrepare(snapshot,results,out var request,out var reason)||request is null)throw new InvalidOperationException("Snapshot financial preparation unavailable: "+reason);
  if(request.EvaluationId!=snapshot.Identity.EvaluationId||request.Snapshot.SnapshotHash!=snapshot.SnapshotHash)throw new InvalidDataException("Prepared request does not belong to this evaluation.");
  var bytes=EsDailySnapshotRiskInputCodec.Encode(request);
  if(bytes.Length>maximumBytes)throw new InvalidOperationException("Prepared request exceeds declared byte limit.");
  var frozen=EsDailySnapshotRiskInputCodec.Decode(bytes);
  var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
  var receipt=new EsDailySnapshotOpeningReceipt(snapshot.Identity.EvaluationId,snapshot.SnapshotHash!,hash,"NotDispatchedByProfile",bytes.ToImmutableArray(),null);
  if(!policy.AllowFinancialCommit){
   lock(gate){
    if(collected.TryGetValue(receipt.EvaluationId,out var prior)){
     if(prior.RequestHash!=hash||prior.SnapshotHash!=receipt.SnapshotHash)throw new InvalidDataException("Conflicting prepared command for an evaluation.");
     return;
    }
    if(collected.Count>=maximumItems||bytes.Length>maximumBytes-heldBytes)throw new InvalidOperationException("Prepared command collector capacity exhausted.");
    collected.Add(receipt.EvaluationId,receipt);heldBytes+=bytes.Length;
   }
   observe(receipt);return;
  }
  if(protection is null){observe(receipt with{Disposition="TechnicalHandoffNotReady",TechnicalReason="ProtectionAdmissionOwnerUnavailable"});return;}
  EsDailySnapshotProtectionAdmission admission;
  try{admission=await protection.AcquireAsync(frozen,token).ConfigureAwait(false);}
  catch(Exception error)when(!token.IsCancellationRequested && error is IOException or InvalidOperationException or ArgumentException)
  {observe(receipt with{Disposition="TechnicalHandoffNotReady",TechnicalReason="ProtectionAdmissionFailed:"+error.GetType().Name+":"+error.Message[..Math.Min(error.Message.Length,256)]});return;}
  using var protectionLease=admission.Lease;
  if(!admission.Ready||protectionLease is null){observe(receipt with{Disposition="TechnicalHandoffNotReady",TechnicalReason=admission.Reason});return;}
  token.ThrowIfCancellationRequested();protectionLease.RequireCurrent(frozen);
  var protectedInput=frozen with{Protection=protectionLease.Proof};
  // Original immutable protection provenance travels in the durable financial proposal, independently of this observer.
  var protectedBytes=EsDailySnapshotRiskInputCodec.Encode(protectedInput);
  if(protectedBytes.Length>maximumBytes)throw new InvalidOperationException("Protected request exceeds declared byte limit.");
  protectedInput=EsDailySnapshotRiskInputCodec.Decode(protectedBytes);
  receipt=receipt with{PreparedRequest=protectedBytes.ToImmutableArray(),RequestHash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(protectedBytes)),Protection=protectionLease.Proof};
  protectionLease.RequireCurrent(protectedInput);
  // One actual call; financial recovery owns unknown outcomes under the original identity.
  var actual=await dispatch!(protectedInput,token).ConfigureAwait(false);
  observe(receipt with{Disposition="OwnerReceipt",OwnerReceipt=actual,Protection=protectionLease.Proof});
 }
}
