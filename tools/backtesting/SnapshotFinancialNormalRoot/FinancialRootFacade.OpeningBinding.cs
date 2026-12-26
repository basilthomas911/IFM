using System.Collections.Immutable;
using Ifm.SnapshotFinancialCausality;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed partial class FinancialRootFacade
{
 IEsDailySnapshotProtectionAdmission? actualOpeningProtection;
 void RequireActualOpeningFrame()
 {
  var frame=provider.GetRequiredService<FinancialCausalWorkRegistry>().RequireCurrentRootFrame(clock,owner);
  lock(actualFinancialFrameLeases)if(!actualEstablishedFrameLeases.Contains(frame))throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_ESTABLISHED_FRAME_LEASE_REQUIRED");
  if(paper?.Ready!=true||!monitorStarted||actors?.IsReady!=true||orderObservations is null||accountObservations?.IsHealthy!=true)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_STARTED_OPENING_OWNERS_REQUIRED");
 }
 internal async ValueTask<EsDailySnapshotProtectionAdmission> AcquireActualOpeningProtectionAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);RequireActualOpeningFrame();
  return actualOpeningProtection is{} actual?await actual.AcquireAsync(input,token).ConfigureAwait(false):new(false,"ActualCommittedProtectionOwnerNotBound",null);
 }
 internal async ValueTask<EsDailySubmissionResult> DispatchActualProtectedOpeningAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.DispatchEstablished,token).ConfigureAwait(false);RequireActualOpeningFrame();
  if(input.Protection is null||actualOpeningProtection is null)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_PROTECTED_INPUT_REQUIRED");
  return await paper!.SubmitSnapshotOpeningAsync(input,token).ConfigureAwait(false);
 }
 public ImmutableArray<EsDailySnapshotOpeningReceipt> ReadActualSnapshotOpeningReceipts()
 {ObjectDisposedException.ThrowIf(disposed,this);return provider.GetRequiredService<FinancialRootOpeningServices>().Read();}
}
