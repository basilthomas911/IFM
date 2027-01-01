using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Actual off-path readback version. Timestamps are never moved by a strategy read.</summary>
public sealed record EsDailyCachedFinancialState(EsDailySnapshotAuxiliaryPublication Publication,long FinancialRevision,
 long FinancialGeneration,Guid OwnerGeneration,long CapturedNs,long ValidUntilNs);

/// <summary>One immutable reusable financial publication. A refresh begun before invalidation
/// cannot reauthorize it afterward. Missing/stale reads never query or fall back to storage.</summary>
public sealed class EsDailyCachedFinancialAuthority
{
 readonly object gate=new();
 readonly EsDailyFinancialPublicationRequest request;
 readonly EsDailySnapshotAuxiliaryPublication unavailable;
 readonly string? expectedAccount,expectedBroker;
 EsDailyCachedFinancialState? current;
 EsDailyCachedFinancialState? lastQualified;
 bool refreshPending,observedGenerationNeedsRefresh;
 long captureRevision;
 EsDailyWaveFinancialInput? lastPosition;
 EsDailySnapshotAuxiliaryPublication? lastAuthority;
 string? lastReason;
 EsDailyCachedFinancialState? lastCapturedKnown;
 long lastCapturedGeneration;
 bool lastPending;
 EsDailyTypedFinancialCapture lastCapture;
 long invalidation,highestRevision,highestGeneration;
 public EsDailyCachedFinancialAuthority(EsDailyFinancialPublicationRequest request,string? expectedAccount=null,string? expectedBroker=null){
  ArgumentNullException.ThrowIfNull(request);this.request=request;this.expectedAccount=expectedAccount;this.expectedBroker=expectedBroker;unavailable=EsDailySnapshotFinancialProjection.Missing(request,0);
 }
 public long RefreshGeneration {get{lock(gate)return invalidation;}}
 public long? ValidUntilNs {get{lock(gate)return current?.ValidUntilNs;}}
 public EsDailyCachedFinancialState? Current {get{lock(gate)return current;}}
 public bool RefreshPending {get{lock(gate)return refreshPending||observedGenerationNeedsRefresh;}}
 /// <summary>Unknown/failed refresh is a hard unavailability; it cannot be relabelled a normal transition.</summary>
 public void Invalidate(){lock(gate){invalidation=checked(invalidation+1);current=null;lastQualified=null;refreshPending=false;observedGenerationNeedsRefresh=false;}}
 /// <summary>A normal material callback blocks admission immediately while the independent worker refreshes.
 /// The retained version identifies only the known scope; it is never returned as spending authority.</summary>
 public void InvalidateForKnownChange(){lock(gate){invalidation=checked(invalidation+1);lastQualified=current??lastQualified;current=null;refreshPending=lastQualified is not null;}}
 public bool Publish(EsDailyCachedFinancialState state,long expectedRefreshGeneration){
  ArgumentNullException.ThrowIfNull(state);
  // Cold version preparation must not hold the lock used by strategy cache reads.
  foreach(var target in state.Publication.Targets.Values)
   if(target.Extensions.TryGetValue(EsDailyCapturedRiskAuthorityCodec.ExtensionKey,out var node)&&node is EsDailyCanonicalValue.Map)
    EsDailyCapturedRiskAuthorityCodec.PrepareCached(node);
  lock(gate){
   if(expectedRefreshGeneration!=invalidation)return false;
   var p=state.Publication;
   if(p.Namespace!=request.Namespace||p.EvaluationScopeId!=request.Scope||p.Contract!=request.Contract||
    p.SessionDate!=request.Session.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)||
    p.AvailableNs!=state.CapturedNs||state.CapturedNs<=0||state.ValidUntilNs<=state.CapturedNs||
    state.FinancialRevision<=0||state.FinancialGeneration<=0||state.OwnerGeneration==Guid.Empty)
    throw new InvalidDataException("ES_DAILY.CACHED_FINANCIAL.VERSION_SCOPE");
   if(state.FinancialRevision<highestRevision||state.FinancialGeneration<highestGeneration)return false;
   if(current is{} prior&&state.CapturedNs<prior.CapturedNs)return false;
   highestRevision=state.FinancialRevision;highestGeneration=state.FinancialGeneration;current=state;lastQualified=state;refreshPending=false;observedGenerationNeedsRefresh=false;return true;
  }
 }
 /// <summary>Pin one cached authority version and require the captured position's ledger revision
 /// to match. A concurrent refresh cannot create a mixed-revision wave; mismatch is explicit unavailable.</summary>
 public EsDailyTypedFinancialCapture Capture(EsDailyWaveFinancialInput position,long cut,long actualFinancialGeneration,
  Guid actualOwnerGeneration,bool openingAllowed,bool outcomeUnknown=false){
  ArgumentNullException.ThrowIfNull(position);
  lock(gate){
   var known=current??lastQualified;
   var positionKnown=position.AdmissionState==EsDailyStrategyAdmissionState.Normal&&
    position.PositionState!=EsDailyWavePositionState.UnavailableUnresolved&&Enum.IsDefined(position.PositionState)&&position.SignedQuantity.HasValue&&position.AdmissionRevision>0&&position.FinancialRevision is >0&&
    position.RuntimeId==request.Scope&&position.Contract==request.Contract&&position.TradingValueDate==request.Session&&
    position.OwnerGeneration==actualOwnerGeneration&&actualOwnerGeneration!=Guid.Empty&&
    (expectedAccount is null||position.Account==expectedAccount)&&(expectedBroker is null||position.Broker==expectedBroker);
   string? reason=outcomeUnknown?"FinancialOutcomeUnknown":!positionKnown?"FinancialPositionPublicationUnavailable":
    known is null||known.CapturedNs>cut||cut>=known.ValidUntilNs||known.OwnerGeneration!=actualOwnerGeneration||
    actualFinancialGeneration<known.FinancialGeneration?"CachedFinancialAuthorityUnavailable":null;
   // The callback and the durable generation may become visible in either order. Both are
   // known changes, never permission to reuse stale Flat. Likewise Publish and the owner's
   // ledger-revision publication can straddle this read; block until the pair agrees.
   var pending=reason is null&&positionKnown&&(refreshPending||known!.FinancialGeneration<actualFinancialGeneration||
    current is not null&&position.FinancialRevision!=current.FinancialRevision);
   if(pending&&known!.FinancialGeneration<actualFinancialGeneration)observedGenerationNeedsRefresh=true;
   if(reason is null&&!pending&&(current is null||current.FinancialGeneration!=actualFinancialGeneration))reason="CachedFinancialAuthorityUnavailable";
   if(reason is null&&!pending&&position.FinancialRevision!=current!.FinancialRevision)reason="CachedFinancialRevisionMismatch";
   var authority=reason is null&&!pending&&openingAllowed?current!.Publication:unavailable;
   if(position==lastPosition&&ReferenceEquals(authority,lastAuthority)&&reason==lastReason&&pending==lastPending&&ReferenceEquals(known,lastCapturedKnown)&&actualFinancialGeneration==lastCapturedGeneration)return lastCapture;
   var observed=position with{FinancialPublicationRevision=checked(++captureRevision),AuthorityRefreshPending=pending,
    FinancialAuthorityUnavailableReason=reason,Reason=pending?$"Cached authority financial revision {known!.FinancialRevision}, generation {known.FinancialGeneration}; observed position financial revision {position.FinancialRevision}, active financial generation {actualFinancialGeneration}; matching refreshed authority is required":position.Reason};
   lastPosition=position;lastAuthority=authority;lastReason=reason;lastPending=pending;lastCapturedKnown=known;lastCapturedGeneration=actualFinancialGeneration;
   return lastCapture=new(authority,observed);
  }
 }
 public EsDailySnapshotAuxiliaryPublication Read(long cut,long actualFinancialGeneration,Guid actualOwnerGeneration,bool openingAllowed){
  lock(gate){
   return openingAllowed&&current is{} value&&value.CapturedNs<=cut&&cut<value.ValidUntilNs&&
    value.FinancialGeneration==actualFinancialGeneration&&value.OwnerGeneration==actualOwnerGeneration
    ?value.Publication:unavailable;
  }
 }
}





