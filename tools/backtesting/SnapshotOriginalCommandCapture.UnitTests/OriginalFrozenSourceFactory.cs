using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Realtime.Actor;
using TomasAI.IFM.Domain.MarketData.Analytics.RegimeDiscovery;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Feed.Shared.FuturesMarketPrice.Events;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace NormalCommandCaptureTests;
// Exact pre-extraction FreezeTrade body retained from the separately pinned baseline source.
internal sealed class OriginalFrozenSourceFactory(IFuturesItiSignalRealtimeContext context,TimeProvider businessClock)
{
 readonly FuturesAtrHotCacheReader atr=new();readonly EsDailyCausalInputCapture esDailyInputs=new();readonly HashSet<Guid> verifiedEpochs=[];readonly HashSet<Guid> recent=[];
 public void VerifyEpoch(Guid epoch)=>verifiedEpochs.Add(epoch);
    public GenerateFuturesItiSignalCommand? Capture(FuturesMarketPriceUpdatedRealtimeEvent source,bool stageOnly)
    {
        var trade=source.Price.Trade??throw new InvalidDataException("ITI source has no original trade.");
        var contractReady = context.MarketDataApi.TryGetOnTheRunFuturesContract("ES", out var contract);
        if (contractReady && !string.Equals(contract.ContractId, source.Price.ContractId, StringComparison.Ordinal)) return null;
        var usable = FuturesMarketPriceUpdated.IsUsableTradeEvent(source, out _, out var unavailable);
        if (source.EntityId.ContractId != source.Price.ContractId || source.EntityId.ValueDate != source.Price.ValueDate
            || trade.StreamEpochId == Guid.Empty || trade.TradeOrdinal <= 0 || string.IsNullOrWhiteSpace(source.SourceDataset))
            throw new InvalidOperationException("ITI ordered source identity is absent or inconsistent.");
        // VX is optional context for ATR-based Daily input, not an admission prerequisite.
        _ = FuturesMarketPriceUpdated.TryGetCurrentVxPrice(context, out var vxPrice, out _);
        DailyItiAtrThreshold? threshold = null;
        if (atr.TryGetLatest(source.Price.ContractId, TimeFrameType.FiveMinutes, out var current)
            && current is { IsWarm: true, PeriodLength: 14, AtrValue: > 0, Metadata.IsValid: true }
            && double.IsFinite(current.AtrValue))
        {
            var value = new DailyItiAtrThreshold(source.Price.ContractId, current.AtrValue,
                current.Metadata.MarketDataAsOfUtc.UtcDateTime, current.Metadata.CalculatedAtUtc.UtcDateTime, current.Metadata.SourceSequence);
            if (value.IsUsableAt(source.Price.ContractId, trade.EventTimestamp.UtcDateTime)) threshold = value;
        }
        if (threshold is null) unavailable = "ITI completed five-minute ATR(14) input is unavailable or stale.";
        if (!contractReady) unavailable = "ITI current ES contract metadata is not ready.";
        var identity = $"ITI|{source.Price.ContractId}|{source.Price.ValueDate:yyyyMMdd}|{source.SourceDataset}|{source.Price.PublisherId}|{source.Price.InstrumentId}|{trade.StreamEpochId:N}|{trade.TradeOrdinal}";
        var command = new GenerateFuturesItiSignalCommand(source.Price.ContractId, source.Price.ValueDate, TimeFrameType.Daily,
            trade.EventTimestamp.UtcDateTime, (double)trade.LastPrice, vxPrice);
        _ = RegimeDiscoverySignalCacheAdapter.TryGetLatestEma(source.Price.ContractId, TimeFrameType.FiveMinutes, out var morningEma);
        var morning = EsMorningObservationCapture.Capture(source, morningEma) with { ContractVerified = contractReady, TradeUsable = usable };
        command = command with
        {
            CommandId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0,16)),
            Subject = new(ActorType.Command, GenerateFuturesItiSignalCommand.Actor, GenerateFuturesItiSignalCommand.Verb, command.EntityId.Format()),
            DailyAtr = threshold, RequireDailyAtr = true, InputsFrozen = true,
            StrategyDelivery = FuturesItiDeliveryProvenance.ForIntake(businessClock),
            MorningObservation = morning,
            EsDailyInputs = esDailyInputs.Capture(source.Price.ContractId, source.Price.ValueDate, trade.EventTimestamp.UtcDateTime, morning, morningEma, current),
            SourceCaptureRequired=stageOnly,SourceEventId=stageOnly?source.Id:Guid.Empty,
            InputUnavailableReason = usable && contractReady && threshold is not null ? null : unavailable,
            VerifiedEpochStart = verifiedEpochs.Contains(trade.StreamEpochId),
            SourceCursor = new(source.SourceDataset, source.Price.PublisherId, source.Price.InstrumentId,
                trade.StreamEpochId, trade.TradeOrdinal, trade.SourceSequence, trade.EventTimestamp.UtcDateTime, trade.ReceiveTimestamp.UtcDateTime)
        };
        if (recent.Contains(command.CommandId)
            || FuturesItiLocalCommandEndpoint.Current?.IsProcessedSource(command.StreamId, command.SourceCursor!) == true) return null;
        MessageOrigins.ForPublication(command, businessClock, causationId: source.Id == Guid.Empty ? null : source.Id);
        return command;
    }

}
