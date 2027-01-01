using System.Globalization;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
/// <summary>Test-only declared port, NEVER an actual journal/clock/protection qualification.</summary>
internal sealed class ControlledProtectionFixture:IEsDailySnapshotProtectionAdmission
{
 static readonly Guid Epoch=Guid.Parse("cc032525-815f-48fc-bfcb-cb9ca6e80f6e");
 internal static EsDailyStrategySnapshot Source(EsDailyStrategySnapshot s)
 {
  s=s with{ObservationCut=EsDailyField<EsDailyObservationCut>.Present(s.ObservationCut.Value! with{SourceEpoch=EsDailyField<string>.Present(Epoch.ToString("D"))}),SnapshotHash=null};
  return s with{SnapshotHash=EsDailySnapshotWire.Hash(s,EsDailySnapshotRiskInputCodec.Limits)};
 }
 internal static EsDailySnapshotProtectionProof Proof(EsDailySnapshotRiskInputEnvelope input,Guid grant,Guid generation)
 {
  var s=input.Snapshot;var cut=s.ObservationCut.Value!;long Read(EsDailyField<EsDailyNumber> f)=>long.Parse(f.Value!.ExactText!,CultureInfo.InvariantCulture);
  var session=new EsDailySessionEntityId(Guid.Parse("becc96fa-83cc-45c5-aa8c-213d4a3dd3b2"),DateOnly.ParseExact(s.InstrumentSession.Value!.ValueDate.Value!,"yyyy-MM-dd",CultureInfo.InvariantCulture),s.InstrumentSession.Value.Contract.Value!,"SyntheticControlled.NotActualProtection");
  var frame=new EsDailyExitSourceFrame(1,Read(cut.ExchangeEventNs),6000,1,false,1,false,0){OriginalNativeEpoch=Guid.Parse(cut.SourceEpoch.Value!),OriginalNativeOrdinal=Read(cut.SourceOrdinal),OriginalNativeObservationId=Guid.Parse("c2d01568-68f4-4074-a297-2aecc858e54f")};
  return new(input.EvaluationId,s.SnapshotHash!,"SyntheticControlled.NoActualClock",new(session,Guid.Parse("88540604-8734-4eb3-a99f-f07e1b87faf5"),frame,Guid.Parse("1cf9c8f2-607b-4d06-8344-f2b86d787d6a"),1),16,128,grant,generation){JournalReadLimits=new(4096,64,64,8192,1048576,2097152,8388608,67108864,32,100000)};
 }
 public ValueTask<EsDailySnapshotProtectionAdmission> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token){token.ThrowIfCancellationRequested();return ValueTask.FromResult(new EsDailySnapshotProtectionAdmission(true,"TEST_PORT_ONLY_NOT_ACTUAL_READINESS",new Lease(Proof(input,Guid.Parse("353305c9-64f0-410c-9859-dd586e004660"),Guid.Parse("c1707a55-6783-4a1d-b63d-0148f07804ce")))));}
 sealed class Lease(EsDailySnapshotProtectionProof proof):IEsDailySnapshotProtectionLease
 {
  bool disposed;public EsDailySnapshotProtectionProof Proof=>proof;
  public void RequireCurrent(EsDailySnapshotRiskInputEnvelope input){ObjectDisposedException.ThrowIf(disposed,this);Assert.Equal(proof.EvaluationId,input.EvaluationId);Assert.Equal(proof.SnapshotHash,input.Snapshot.SnapshotHash);}
  public void Dispose()=>disposed=true;
 }
}
