using TomasAI.IFM.Domain.Trade.Futures.Position.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Framework.Serialization;
using System.Security.Cryptography;

namespace TomasAI.IFM.Domain.Trade.Futures.Option.Command.Model;

/// <summary>Reconstructs retained execution state and corrects currency evidence without inventing executions.</summary>
public static class HistoricalOptionAccountRecovery
{
    /// <summary>Identifies the exact persisted representation after a plan's JSON decimal normalization.</summary>
    public static StoredPositionClosingQuote IdentifyRecoveredQuote(StoredPositionClosingQuote quote) => quote with {
        EvidenceId=Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(quote with{EvidenceId=string.Empty}))) };

    public static EstablishedTradeDefinition RestoreTrade(OrderExecutionChangedEvent source,int tradeId)
    {
        var execution=source.OrderExecutionDefinition;
        if(source.EventId<=0 || execution.Status!=OrderExecutionStatus.Filled || execution.PositionType!=TradeOrderPositionType.Opening ||
            source.EntityId!=execution.Id || execution.Components.Count(c=>c.ReservedTradeId==tradeId)!=1)
            throw new InvalidDataException("A committed, fully filled opening execution is required.");
        var component=execution.Components.Single(c=>c.ReservedTradeId==tradeId);
        var fills=execution.Fills.Where(f=>f.ComponentId==component.ComponentId).ToArray();
        if(component.StrategyKind!=TradeStrategyKind.IronCondor || component.Legs.Length!=4 ||
            component.Legs.Any(l=>l.CashMultiplier<=0 || fills.Where(f=>f.TradeLegId==l.TradeLegId && f.ContractId==l.ContractId).Sum(f=>f.SignedQuantity)!=l.SignedQuantity) ||
            fills.Length!=4 || fills.Select(f=>f.ExecutionFillId).Distinct().Count()!=4 ||
            fills.Any(f=>f.ExecutionAttemptId!=execution.ExecutionAttemptId || f.Price<=0 || f.Commission<0 || string.IsNullOrWhiteSpace(f.ExternalExecutionId)))
            throw new InvalidDataException("Complete original four-leg fill and multiplier evidence required.");
        var id=new TradeEntityId(execution.TradeOrderId.PortfolioId,execution.TradeOrderId.FundId,execution.TradeOrderId.OrderId,tradeId);
        var retained=source.CreatedTrades.SingleOrDefault(t=>t.Id==id);
        if(retained is not null)
        {
            if(retained.SourceComponentId!=component.ComponentId || retained.ExecutionAttemptId!=execution.ExecutionAttemptId ||
                retained.OpeningCommission!=fills.Sum(f=>f.Commission) ||
                !retained.OriginalFills.OrderBy(f=>f.ExecutionFillId).SequenceEqual(fills.OrderBy(f=>f.ExecutionFillId)) ||
                !retained.Legs.OrderBy(l=>l.TradeLegId).SequenceEqual(component.Legs.OrderBy(l=>l.TradeLegId)) || retained.ClosingFills.Length!=0)
                throw new InvalidDataException("Retained established trade conflicts with its original execution.");
            return retained;
        }
        return new() {Id=id,AssetFamily=TradeAssetFamily.FuturesOption,StrategyKind=component.StrategyKind,
            SourceComponentId=component.ComponentId,ExecutionAttemptId=execution.ExecutionAttemptId,Status=EstablishedTradeStatus.Open,
            Legs=component.Legs,OriginalFills=fills,OpeningValue=fills.Sum(f=>f.SignedQuantity*f.Price),
            OpeningCommission=fills.Sum(f=>f.Commission),EstablishedAtUtc=fills.Max(f=>f.FilledAtUtc),EvidenceRevision=1};
    }

    public static StrategyPositionSnapshot CorrectPositionMultiplier(StrategyPositionSnapshot current,EstablishedTradeDefinition corrected,DateTime auditedAtUtc)
    {
        if(auditedAtUtc.Kind!=DateTimeKind.Utc || current.Id.Trade!=corrected.Id || !current.IsOpen || corrected.ClosingFills.Length!=0 ||
            corrected.Legs.Length!=4 || corrected.Legs.Select(l=>l.CashMultiplier).Distinct().Count()!=1 || corrected.Legs[0].CashMultiplier<=0 ||
            current.Legs.Length!=4 || current.Legs.Any(l=>!corrected.Legs.Any(x=>x.TradeLegId==l.TradeLegId && x.ContractId==l.ContractId && x.SignedQuantity==l.SignedQuantity)))
            throw new InvalidDataException("The exact open position, corrected legs and UTC audit time are required.");
        var multiplier=corrected.Legs[0].CashMultiplier;
        var next=checked(current.PositionSequence+1);
        var result=current with {ContractCashMultiplier=multiplier,Legs=current.Legs.Select(l=>l with {CashMultiplier=multiplier}).ToArray(),
            PositionSequence=next,HistoryAsOfUtc=auditedAtUtc,HistoryPositionSequence=next,HistoryValuation=null,
            OpeningCommission=corrected.OpeningCommission,OpeningValueDate=corrected.TradeDate};
        return StrategyPositionCurrencyPnl.Apply(result,corrected);
    }

    public static StrategyPositionSnapshot RestorePosition(EstablishedTradeDefinition trade)
    {
        var machine=new StrategyPositionActorStateMachine();
        var decision=machine.Open(trade,StrategyPositionId.Create(trade.Id,trade.StrategyKind).PositionId,trade.EstablishedAtUtc);
        return decision.Accepted && machine.Current is {} current ? current : throw new InvalidDataException("Original execution cannot establish a position.");
    }

    public static StrategyPositionSnapshot RestoreExpiredPosition(EstablishedTradeDefinition trade,DateOnly date,
        IReadOnlyList<StoredPositionClosingQuote> quotes)
    {
        var original=RestorePosition(trade);
        var boundary=TomasAI.IFM.Domain.MarketData.Shared.FuturesTradingValueDate.GetSessionEndUtc(date).UtcDateTime;
        VerifiedExpiryFixing.RequireOffsetDelivery(original,quotes,boundary);
        var map=quotes.ToDictionary(q=>q.ContractId,StringComparer.Ordinal);
        var definitive=original.Legs.Sum(l=>(map[l.ContractId].MarkPrice-l.OpeningPrice)*l.SignedQuantity);
        // The original opening row is retained separately. After expiry the definitive
        // payoff is also the opening baseline of each later session, so daily change is zero.
        var baseline=original with{Phase=StrategyPositionPhase.MarkToMarket,ValueDate=date,AsOfUtc=boundary,DailyOpeningPnl=definitive,
            HistoryAsOfUtc=boundary,HistoryPositionSequence=2};
        return StoredQuotePositionEndOfDayRecovery.Recover(baseline,baseline,date,boundary,quotes).Current;
    }
}
