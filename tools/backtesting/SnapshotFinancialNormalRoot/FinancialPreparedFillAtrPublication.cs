using TomasAI.IFM.Shared.EventSourcing;
using MessagePack;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.EventSourcing;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Events;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesTradeSessionBarSignal;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Pinned completed bars derived independently from the same original archive. This is input, not an ATR result or receipt.</summary>
public sealed record FinancialPreparedExitAtrSeed(WorkerPinnedFile CompletedBars,string OriginalSourceSha256,long AvailableByNs)
{
 public void Validate(){if(CompletedBars is null||CompletedBars.Bytes is <1 or >4194304||OriginalSourceSha256 is not{Length:64}||!OriginalSourceSha256.All(char.IsAsciiHexDigitLower)||AvailableByNs<=0)throw new InvalidDataException("FINANCIAL.SELECTED_ATR.EXPLICIT_ORIGINAL_BAR_SEED_REQUIRED");WorkerV2Files.Verify(CompletedBars);}
}
public sealed record FinancialPreparedFillAtrPublication(Guid CommandId,EsDailyIndicatorEvidence ActualReceipt,string OriginalSourceSha256,string CompletedBarsSha256,long OriginalPreparationNs,bool FinancialReadinessInferred=false);
public sealed partial class FinancialRootFacade
{
 FinancialPreparedDeploymentBinding? preparedFillAtrBinding;string? preparedFillAtrOriginalArchiveSha256;FinancialPreparedFillAtrPublication? preparedFillAtrPublication;
 internal void BindPreparedFillAtrInputs(FinancialPreparedDeploymentBinding? binding){if(startup is not null||preparedFillAtrBinding is not null)throw new InvalidOperationException("FINANCIAL.SELECTED_ATR.ONE_BEFORE_STARTUP_BINDING_REQUIRED");preparedFillAtrBinding=binding;}
 public async Task<FinancialPreparedFillAtrPublication?> PublishActualPreparedFillAtrAsync(TimeSpan maximumWait,CancellationToken token)
 {
  if(preparedFillAtrBinding?.SelectedExitAtrSeed is not{} seed)return null;
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);preparedFillAtrBinding.Require(clock,owner);seed.Validate();
  if(preparedFillAtrPublication is not null||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true||actualNativeSourceOwners is null||
   maximumWait<=TimeSpan.Zero||maximumWait>TimeSpan.FromSeconds(30)||seed.OriginalSourceSha256!=preparedFillAtrOriginalArchiveSha256||seed.AvailableByNs>clock.GetTimestamp()||
   !provider.GetRequiredService<EsDailyNativeSessionIngress>().CaptureSelectedExitFacts||!registry.ImplementationTypes.Contains(typeof(TomasAI.IFM.Domain.MarketData.Analytics.FuturesAtrSignal.Command.Actor.FuturesAtrSignalCommandActor)))
   throw new InvalidOperationException("FINANCIAL.SELECTED_ATR.ORIGINAL_STARTED_PREPARED_OWNER_REQUIRED");
  var bars=ReadPreparedFillAtrBars(seed,invocation.Subject.Contract,actualNativeSourceOwners.SourceBinding.Session.Date,clock.GetTimestamp());
  var id=new FuturesAtrSignalEntityId(invocation.Subject.Contract,actualNativeSourceOwners.SourceBinding.Session.Date,TimeFrameType.FiveMinutes,14);
  var command=new StartFuturesAtrSignalCommand(id){CommandId=Guid.NewGuid(),Subject=new(ActorType.Command,StartFuturesAtrSignalCommand.Actor,StartFuturesAtrSignalCommand.Verb,id.Format()),HistoricalSeed=bars};
  MessageOrigins.ForPublication(command,clock);
  using var deadline=new CancellationTokenSource(maximumWait,owner.PhysicalTime);using var stop=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
  var accepted=await owner.RunIoAsync(async ct=>await provider.GetRequiredService<IActorService>().RequestAsync<StartFuturesAtrSignalCommand,FuturesAtrSignalEntityId>(command,ct),stop.Token).ConfigureAwait(false);
  if(!accepted.Success)throw new InvalidOperationException("FINANCIAL.SELECTED_ATR.NORMAL_START_REJECTED");
  var db=provider.GetRequiredService<IEventSourceActorDbContext>();
  while(true)
  {
   await RequireActualFinancialFrameWorkAsync(stop.Token).ConfigureAwait(false);preparedFillAtrBinding.Require(clock,owner);
   var sourceStream=new ActorSubject(ActorType.Command,GenerateFuturesAtrSignalCommand.Actor,GenerateFuturesAtrSignalCommand.Verb,id.Format()).StreamId;
   var completed=await owner.RunIoAsync(ct=>db.ReadAggregateCheckpointWindowAsync(sourceStream,sourceStream+".PreparedFillAtrCompletion",ct,maximumCheckpointRevision:0,replayAfter:0),stop.Token).ConfigureAwait(false);
   if(completed.Rows.Any(row=>row.Event is{} source && source.EventVersion>0 && IsActualPreparedFillAtrCompletion(source.ToDomainEvent(),command.CommandId,id,bars[^1])))
   {
    var actual=await owner.RunIoAsync(ct=>provider.GetRequiredService<EsDailyIndicatorReceiptReader>().ReadFillAtrAsync(id.ContractId,id.ValueDate,clock.GetTimestamp(),ct),stop.Token).ConfigureAwait(false);
    if(actual.BarEndNs!=(bars[^1].IntervalEndUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100||actual.PublishedNs>clock.GetTimestamp()||actual.AtrEventLogId<=0)
     throw new InvalidDataException("FINANCIAL.SELECTED_ATR.GENUINE_SOURCE_READBACK_MISMATCH");
    var original=await owner.RunIoAsync(ct=>db.GetEventLogByEventIdAsync(actual.AtrEventLogId,ct),stop.Token).ConfigureAwait(false);
    if(original?.ToDomainEvent() is not FuturesAtrSignalGeneratedEvent recorded||recorded.CommandId!=command.CommandId||recorded.Id!=actual.AtrEventId||recorded.EntityId!=id||recorded.FuturesAtrCheckpoint?.LastObservationId!=bars[^1].ObservationId)
     throw new InvalidDataException("FINANCIAL.SELECTED_ATR.ORIGINAL_NORMAL_COMMAND_RECEIPT_REQUIRED");
    var result=new FinancialPreparedFillAtrPublication(command.CommandId,actual,seed.OriginalSourceSha256,seed.CompletedBars.Sha256,clock.GetTimestamp());
    WorkerV2Files.WriteImmutable(Path.Combine(invocation.Worker.MutableDirectory,"selected-fill-atr-publication.json"),result);return preparedFillAtrPublication=result;
   }
   await Task.Delay(TimeSpan.FromMilliseconds(50),owner.PhysicalTime,stop.Token).ConfigureAwait(false);
  }
 }
 public static bool IsActualPreparedFillAtrCompletion(IEvent fact,Guid commandId,FuturesAtrSignalEntityId owner,FuturesTradeSessionBarReadModel finalBar)
  => fact is FuturesAtrSignalGeneratedEvent generated && generated.EventId>0 && generated.CommandId==commandId && generated.EntityId==owner && generated.FuturesAtrCheckpoint is{} checkpoint && checkpoint.LastObservationId==finalBar.ObservationId && checkpoint.LastSourceSequence==finalBar.LastSourceSequence && checkpoint.LastIntervalEndUtc==finalBar.IntervalEndUtc;
 public static FuturesTradeSessionBarReadModel[] ReadPreparedFillAtrBars(FinancialPreparedExitAtrSeed seed,string contract,DateOnly date,long preparationNs)
 {
  seed.Validate();if(seed.AvailableByNs>preparationNs)throw new InvalidDataException("FINANCIAL.SELECTED_ATR.FUTURE_SEED_FORBIDDEN");
  var bars=MessagePackSerializer.Deserialize<FuturesTradeSessionBarReadModel[]>(WorkerV2Files.Read(seed.CompletedBars.Path,4194304));
  if(bars.Length is <34 or >512)throw new InvalidDataException("FINANCIAL.SELECTED_ATR.BOUNDED_WARM_BAR_SEED_REQUIRED");
  long previous=0;foreach(var bar in bars){var end=(bar.IntervalEndUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100;var publication=(bar.CalculatedAtUtc.UtcTicks-DateTime.UnixEpoch.Ticks)*100;
   if(new FuturesTradeSessionBarReadModelValidationRules().Execute(bar).Length!=0||!bar.IsComplete||!bar.IsValid||bar.ContractId!=contract||bar.ValueDate>date||bar.MarketSeriesIdentity!=MarketSeriesIdentity.ForContract(contract)||bar.TimeFrame!=TimeFrameType.FiveMinutes||end<=previous||end%300_000_000_000L!=0||publication<end||publication>seed.AvailableByNs||end>seed.AvailableByNs)
    throw new InvalidDataException("FINANCIAL.SELECTED_ATR.ORIGINAL_COMPLETED_BAR_SCOPE_REQUIRED");previous=end;}
  return bars;
 }
}




