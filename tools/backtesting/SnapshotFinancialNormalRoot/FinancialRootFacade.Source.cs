using MessagePack;
using Ifm.SnapshotFinancialComposition;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotNativeJournalProducer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.OperationsHealth;
using TomasAI.IFM.Application.MarketData.Rust.Replay;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialActualSourceActivation(Guid ActualCommandId,long ActualCommittedRevision,EsDailySessionDefinition ActualSource,bool FinancialReadinessInferred=false);
public sealed partial class FinancialRootFacade
{
 EsDailySessionDefinition? actualProtectionSource;NativeJournalBinding? actualProtectionSourceBinding;FinancialNativeSourceOwners? actualNativeSourceOwners;bool sourceActivationEntered;
 public async Task<FinancialActualSourceActivation> ActivateActualFactsOnlySourceAsync(ActivateEsDailySessionCommand authoredSource,FuturesContractV3ReadModel actualNativeDefinition,NativeJournalBinding binding,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(sourceActivationEntered||actors?.IsReady!=true||!ActorSystemBootstrap.For(actors).BusinessIsActive)throw new InvalidOperationException("FINANCIAL.SOURCE.ACTUAL_FRESH_ACTIVE_OWNER_REQUIRED");
  FinancialSourceActivationGuard.Require(invocation.Subject,binding,authoredSource,actualNativeDefinition.ContractId);
  sourceActivationEntered=true;var db=provider.GetRequiredService<IDbContextFactory>();var read=new EsDailySourceReadStore(db.ActorEventSourceDb);
  if(await owner.RunIoAsync(ct=>read.SessionAsync(binding.Session,ct),token).ConfigureAwait(false)is not null)throw new InvalidDataException("FINANCIAL.SOURCE.ORIGINAL_FRESH_SESSION_REQUIRED");
  if(definitionsImport is not{IsCompletedSuccessfully:true}||definitionsImportInput is null)throw new InvalidDataException("FINANCIAL.SOURCE.NORMAL_DEFINITION_IMPORT_REQUIRED");
  var definition=definitionsImport.Result;
  var contract=await owner.RunIoAsync(ct=>db.SecuritiesDb.GetFuturesContractAsync(actualNativeDefinition.ContractId,ct),token).ConfigureAwait(false);
  var committed=await owner.RunIoAsync(_=>db.ActorEventSourceDb.HasEventForCommandAsync(definition.ActualCommandId),token).ConfigureAwait(false);
  var catalogRevision=await owner.RunIoAsync(ct=>db.SecuritiesDb.ReadCatalogRevisionAsync(TomasAI.IFM.Domain.MarketData.Shared.SecuritiesCatalogStreams.Futures,ct),token).ConfigureAwait(false);
  if(definition.ActualCommandId==Guid.Empty||definition.ActualCatalogRevision<1||!committed||catalogRevision<definition.ActualCatalogRevision||!SameDeclaredMembership(contract,definitionsImportInput)||contract!.OnTheRun!=definition.ActualOnTheRun||contract.Rollover!=definition.ActualRollover||!SameActualDefinition(contract,actualNativeDefinition))throw new InvalidDataException("FINANCIAL.SOURCE.COMMITTED_NORMAL_DEFINITION_REQUIRED");
  MessageOrigins.Capture(authoredSource,clock);
  var reply=await owner.RunIoAsync(async ct=>await provider.GetRequiredService<TomasAI.IFM.Shared.EventModelActor.Contracts.IActorService>().RequestAsync<ActivateEsDailySessionCommand,EsDailySessionEntityId>(authoredSource,ct),token).ConfigureAwait(false);
  if(!reply.Success)throw new InvalidDataException("FINANCIAL.SOURCE.ACTUAL_NORMAL_ACTIVATION_REJECTED:"+reply.ErrorMessage);
  var actual=await owner.RunIoAsync(ct=>read.SessionAsync(binding.Session,ct),token).ConfigureAwait(false)??throw new InvalidDataException("FINANCIAL.SOURCE.COMMITTED_ACTIVATION_MISSING");
  if(actual.Id!=binding.Session||actual.Revision<=0||actual.LastOrdinal!=0||!MessagePackSerializer.Serialize(actual.Activation).AsSpan().SequenceEqual(MessagePackSerializer.Serialize(authoredSource.Activation)))throw new InvalidDataException("FINANCIAL.SOURCE.COMMITTED_ACTIVATION_MISMATCH");
  actualProtectionSource=actual;actualProtectionSourceBinding=binding;return new(authoredSource.CommandId,actual.Revision,actual);
 }
 public async Task<FinancialNativeSourceOwners> CreateActualNativeSourceOwnersAsync(IReplayMarketEpoch actualNative,NativeJournalBinding binding,EsDailyJournalReadLimits limits,WorkerPinnedFile calibration,string allowedInputRoot,string originalSourceSha256,int maximumCalibrationBytes,int maximumCalibrationRows,CancellationToken token)
 {
  await RequireActualEffectAsync(WorkerEpochEffect.Startup,token).ConfigureAwait(false);
  if(actualProtectionSource is null||binding!=actualProtectionSourceBinding||actualNativeSourceOwners is not null)throw new InvalidOperationException("FINANCIAL.SOURCE.ACTUAL_COMMITTED_ONE_SHOT_SOURCE_BINDING_REQUIRED");
  var originals=provider.GetService<IEsDailyOriginalJournalReaderFactory>()?.Create(limits)??new EsDailyBoundedOriginalJournalReader(provider.GetRequiredService<IDbContextFactory>(),limits);
  preparedFillAtrOriginalArchiveSha256=originalSourceSha256;
  return actualNativeSourceOwners=new(clock,actualNative,binding,provider.GetRequiredService<EsDailyNativeSessionIngress>(),actualProtectionSource,originals,calibration,allowedInputRoot,originalSourceSha256,maximumCalibrationBytes,maximumCalibrationRows);
 }
 public NativeJournalOriginalCommandProducer CreateOriginalCommandProducer(IMarketDataApi actualNativeReadonlyApi,FinancialNativeSourceOwners source,int maximumCommands)
 {
  ObjectDisposedException.ThrowIf(disposed,this);owner.RequireAdmission();source.RequireActualClock(clock);
  if(!ReferenceEquals(source,actualNativeSourceOwners)||actualProtectionSource is null||actors?.IsReady!=true)throw new InvalidOperationException("FINANCIAL.SOURCE.ACTUAL_OWNING_SOURCE_REQUIRED");
  var context=new FuturesItiSignalRealtimeContext(actors,actualNativeReadonlyApi,provider.GetRequiredService<LivePipelineEvidence>(),provider.GetRequiredService<FuturesItiSignalRuntimeTelemetry>(),provider.GetRequiredService<ILogger<FuturesItiSignalRealtimeActor>>(),esDailySourceConsumer:source.OrderedSourceConsumer,businessClock:clock);
  return new(context,source.OrderedSourceConsumer,clock,actualProtectionSource.Id.Contract,actualProtectionSource.Id.Date,source.SourceBinding.NativeTradeEpoch,maximumCommands);
 }
}
