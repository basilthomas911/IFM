using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeDriver;
using Ifm.SnapshotFinancialCausality;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialAggregateAdapter;
public sealed class FinancialPrefixEntryOwner(FinancialOwnedInvocationEnvelope e,FinancialNativeSourceOwners sources,SnapshotFinancialClock clock,FinancialCausalWorkRegistry work,AttemptSupervisor owner):IFinancialNativeEntryProducer
{
 long raw;Guid frame;FinancialSealedSourceCut? sealedCut;IFinancialNativeEntryProducer? admitted;
 public void BindAfterGenuineBusinessAdmission(IFinancialOwnedWorkerControl control,IFinancialNativeEntryProducer producer){if(!control.BusinessAdmissionEstablished||control.RunId!=e.Subject.RunId||control.Generation!=e.Subject.ControlGeneration||admitted is not null||sealedCut is not null||sources.ObservedEpoch.HasUnconfirmedFrame||sources.ObservedEpoch.LastAcknowledged?.OriginalRawOrdinal!=(ulong)raw)throw new InvalidOperationException("FINANCIAL.PREFIX.GENUINE_ONE_SHOT_HANDOVER_REQUIRED");admitted=producer;}
 public ValueTask OnActualSourceFrameAsync(FinancialOriginalSourceFrame actual,CancellationToken token){token.ThrowIfCancellationRequested();if(admitted is not null)return admitted.OnActualSourceFrameAsync(actual,token);if(sealedCut is not null||actual.Original.SourceOrdinal<=raw||actual.ActualCausalFrameId!=work.RequireCurrentRootFrame(clock,owner))throw new InvalidDataException("FINANCIAL.PREFIX.ACTUAL_ORDERED_FRAME_REQUIRED");raw=actual.Original.SourceOrdinal;frame=actual.ActualCausalFrameId;return ValueTask.CompletedTask;}
 public Task<FinancialSealedSourceCut> SealAndReadActualCutAsync(CancellationToken token){token.ThrowIfCancellationRequested();if(admitted is not null)return admitted.SealAndReadActualCutAsync(token);if(sealedCut is not null)return Task.FromResult(sealedCut);var ack=sources.ObservedEpoch.LastAcknowledged;if(ack is null||ack.OriginalRawOrdinal!=(ulong)raw||sources.ObservedEpoch.HasUnconfirmedFrame)throw new InvalidOperationException("FINANCIAL.PREFIX.ACTUAL_ACK_REQUIRED");var cut=new WorkerV2FinalCut(clock.GetUtcNow(),work.ReadQuiescentFrameSequence(),"ES.MBP10",raw,ack.ActualApplySequence,"ActualFinancialSourceBoundary",[new("ES.MBP10",raw)]);var path=Path.Combine(e.Worker.MutableDirectory,"aggregate-prefix-seal.json");WorkerV2Files.WriteImmutable(path,new{Subject=e.Subject,Cut=cut,ActualFrame=frame,EntriesPermitted=false});var b=WorkerV2Files.Read(path,1048576);return Task.FromResult(sealedCut=new(e.Subject,cut,new(path,b.Length,WorkerV2Files.Hash(b))));}
}
