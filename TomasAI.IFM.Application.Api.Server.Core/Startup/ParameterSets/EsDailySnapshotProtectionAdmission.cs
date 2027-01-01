using System.Globalization;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

public sealed record EsDailySnapshotProtectionProof(string EvaluationId,string SnapshotHash,string ClockDomain,
    EsDailyCommittedExitFrame? Signal,int MaximumTimerRegistrations,int MaximumCallbacksPerAdvance,Guid GrantId,Guid FinancialOwnerGeneration)
{
    public string Schema{get;init;}="EsDailySnapshotProtectionProof.v1";
    public EsDailyJournalReadLimits? JournalReadLimits{get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EsDailyRamObservation? RamSignal{get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    public EsDailySessionEntityId? ProofSession=>Signal?.Session??RamSignal?.Identity.Session;
}
public interface IEsDailySnapshotProtectionLease:IDisposable
{
    EsDailySnapshotProtectionProof Proof{get;}
    void RequireCurrent(EsDailySnapshotRiskInputEnvelope input);
}
public sealed record EsDailySnapshotProtectionAdmission(bool Ready,string Reason,IEsDailySnapshotProtectionLease? Lease);
public interface IEsDailySnapshotProtectionAdmission
{
    ValueTask<EsDailySnapshotProtectionAdmission> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token);
}
/// <summary>Actual host-owned finite clock/effect barrier and exit monitor lease. No default or declaration-only implementation is registered.</summary>
public interface IEsDailySnapshotProtectionOwner
{
    ValueTask<IEsDailySnapshotProtectionOwnerLease?> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token);
}
public interface IEsDailySnapshotProtectionOwnerLease:IDisposable
{
    EsDailySessionEntityId Session{get;}Guid JournalEpoch{get;}string ClockDomain{get;}
    EsDailySessionEntityId FinancialSession{get;}
    Guid GrantId{get;}Guid FinancialOwnerGeneration{get;}
    int MaximumTimerRegistrations{get;}int MaximumCallbacksPerAdvance{get;}
    EsDailyJournalReadLimits? JournalReadLimits=>null;
    void RequireCurrent();
}
/// <summary>Authenticate genuine already-committed initial/source frames before opening. A detector checkpoint or suppressed publication is never a journal receipt.</summary>
public sealed class CommittedEsDailySnapshotProtectionAdmission(IEsDailyBoundedOriginalJournalReader source,
    IEsDailySnapshotProtectionOwner owner,int maximumJournalFrames):IEsDailySnapshotProtectionAdmission
{
    public async ValueTask<EsDailySnapshotProtectionAdmission> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
    {
        if(maximumJournalFrames<=0)throw new InvalidOperationException("Explicit finite journal frame limit required.");
        source.Limits.Validate();if(source.Limits.MaximumFrames!=maximumJournalFrames)throw new InvalidOperationException("Protection frame limits must match the actual bounded reader.");
        EsDailySnapshotRiskInputCodec.Validate(input);token.ThrowIfCancellationRequested();
        var cut=input.Snapshot.ObservationCut.Value;
        if(cut?.SourceEpoch is not{Status:EsDailyFieldStatus.Present,Value:{} epochText}||!Guid.TryParse(epochText,out var epoch)||epoch==Guid.Empty||
            cut.SourceOrdinal is not{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} ordinalText}}||!long.TryParse(ordinalText,NumberStyles.None,CultureInfo.InvariantCulture,out var ordinal)||ordinal<=0||
            cut.ExchangeEventNs is not{Status:EsDailyFieldStatus.Present,Value:{NumericType:EsDailyNumericType.Int64,ExactText:{} nsText}}||!long.TryParse(nsText,NumberStyles.None,CultureInfo.InvariantCulture,out var ns))
            return new(false,"AuthenticNativeSignalCoordinateUnavailable",null);
        var owned=await owner.AcquireAsync(input,token).ConfigureAwait(false);if(owned is null)return new(false,"FiniteClockEffectAndExitOwnerUnavailable",null);
        try
        {
            owned.RequireCurrent();
            if(owned.JournalReadLimits!=source.Limits)return new(false,"ProtectionOwnerBoundedSourceRecipeMismatch",null);
            if(owned.Session!=owned.FinancialSession||owned.JournalEpoch==Guid.Empty||owned.GrantId==Guid.Empty||owned.FinancialOwnerGeneration==Guid.Empty||string.IsNullOrWhiteSpace(owned.ClockDomain)||owned.MaximumTimerRegistrations<=0||owned.MaximumCallbacksPerAdvance<=0)
                return new(false,"FiniteClockEffectAndExitOwnerInvalid",null);
            var instrument=input.Snapshot.InstrumentSession.Value;
            if(instrument?.Contract.Value!=owned.Session.Contract||!DateOnly.TryParseExact(instrument.ValueDate.Value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date!=owned.Session.Date)
                return new(false,"ProtectionOwnerInstrumentSessionMismatch",null);
            using var cursor=new EsDailyBoundedExitFrameCursor(source,owned.Session,owned.JournalEpoch);
            _=await cursor.ReadAsync(token).ConfigureAwait(false);
            var original=cursor.FindOriginalNative(epoch,ordinal,ns);if(original is null)return new(false,"ActualCommittedInitialOrSourceAnchorUnavailable",null);
            if(original.Frame.SourceUnqualified)return new(false,"CommittedSourceCannotProtectExposure",null);
            var candidate=EsDailyComposedCandidateCodec.Read(input.ActualResults.Single(result=>result.Operator==EsDailyOperator.OrderComposition));
            if(EsDailyExitPolicyVersions.IsMorningBullDual(candidate.ExitPolicyVersion)&&original.Frame.TrendExtremeCoverage!=EsDailyExitPolicyVersions.CompleteTrendExtremeCoverage)
                return new(false,"SelectedExitCompleteNativeCaptureUnavailable",null);
            owned.RequireCurrent();
            var proof=new EsDailySnapshotProtectionProof(input.EvaluationId,input.Snapshot.SnapshotHash!,owned.ClockDomain,original,owned.MaximumTimerRegistrations,owned.MaximumCallbacksPerAdvance,owned.GrantId,owned.FinancialOwnerGeneration){JournalReadLimits=source.Limits};
            var lease=new Lease(owned,proof);owned=null;return new(true,"CommittedAnchorAndOwnedProtectionReady",lease);
        }
        finally{owned?.Dispose();}
    }
    sealed class Lease(IEsDailySnapshotProtectionOwnerLease owner,EsDailySnapshotProtectionProof proof):IEsDailySnapshotProtectionLease
    {
        bool disposed;public EsDailySnapshotProtectionProof Proof=>proof;
        public void RequireCurrent(EsDailySnapshotRiskInputEnvelope input){ObjectDisposedException.ThrowIf(disposed,this);if(input.EvaluationId!=proof.EvaluationId||input.Snapshot.SnapshotHash!=proof.SnapshotHash)throw new InvalidDataException("Protection lease input conflict.");owner.RequireCurrent();}
        public void Dispose(){if(disposed)return;disposed=true;owner.Dispose();}
    }
}
