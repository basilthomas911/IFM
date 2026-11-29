using TomasAI.IFM.Domain.Trade.Futures.Option.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Execution;
using TomasAI.IFM.Tests.Support;
using Newtonsoft.Json;
using TomasAI.IFM.Framework.Serialization;
using System.Security.Cryptography;

namespace TomasAI.IFM.Domain.Trade.UnitTests.TradeFlow;

public sealed class HistoricalOptionAccountRecoveryTests
{
    static OrderExecutionChangedEvent Original()
    {
        var component=Guid.NewGuid();var attempt=Guid.NewGuid();var at=new DateTime(2026,10,6,20,0,0,DateTimeKind.Utc);
        var legs=new[]{1,-1,-1,1}.Select((q,i)=>new TradeLegDefinition{TradeLegId=Guid.NewGuid(),ContractId="ES"+i,
            ContractKey="ES"+i,AssetFamily=TradeAssetFamily.FuturesOption,SignedQuantity=q,CashMultiplier=50,Expiry=new(2026,11,20)}).ToArray();
        return new(){EventId=101,EntityId=new(new(101,701,1701),attempt),OrderExecutionDefinition=new(){TradeOrderId=new(101,701,1701),ExecutionAttemptId=attempt,
            Status=OrderExecutionStatus.Filled,PositionType=TradeOrderPositionType.Opening,
            Components=[new(){ComponentId=component,ReservedTradeId=1101,StrategyKind=TradeStrategyKind.IronCondor,Legs=legs}],
            Fills=legs.Select((l,i)=>new ExecutionFillEvidence{ExecutionFillId=Guid.NewGuid(),ExecutionAttemptId=attempt,ComponentId=component,
                TradeLegId=l.TradeLegId,ContractId=l.ContractId,SignedQuantity=l.SignedQuantity,Price=i==1?14.05m:1,Commission=.65m,FilledAtUtc=at,ExternalExecutionId="original-"+i}).ToArray()}};
    }
    [Fact]
    public void RetainedOpeningRestoresTradeAndPositionWithoutReplacingExecutionEvidence()
    {
        var source=Original();var trade=HistoricalOptionAccountRecovery.RestoreTrade(source,1101);
        Assert.Equal(-13.05m,trade.OpeningValue);Assert.Equal(2.60m,trade.OpeningCommission);
        Assert.Equal(source.OrderExecutionDefinition.Fills,trade.OriginalFills);
        var position=HistoricalOptionAccountRecovery.RestorePosition(trade);
        Assert.True(position.IsOpen);Assert.Equal(50,position.ContractCashMultiplier);Assert.Equal(4,position.Legs.Length);
        Assert.Equal(0,position.RealizedPnl);Assert.Equal(0,position.UnrealizedPnl);
        Assert.Equal(trade,HistoricalOptionAccountRecovery.RestoreTrade(source with{CreatedTrades=[trade]},1101));
    }
    [Fact]
    public void MultiplierRepairPreservesMarksAndHistoryIdentityWhileCurrencyConvertsExactlyOnce()
    {
        var trade=HistoricalOptionAccountRecovery.RestoreTrade(Original(),1101);
        var original=HistoricalOptionAccountRecovery.RestorePosition(trade) with{ContractCashMultiplier=1,PositionSequence=20,UnrealizedPnl=-42.30m,
            Legs=HistoricalOptionAccountRecovery.RestorePosition(trade).Legs.Select(l=>l with{CashMultiplier=1}).ToArray()};
        var audit=new DateTime(2026,11,28,20,0,0,DateTimeKind.Utc);
        var corrected=HistoricalOptionAccountRecovery.CorrectPositionMultiplier(original,trade,audit);
        Assert.Equal(21,corrected.PositionSequence);Assert.Equal(audit,corrected.HistoryAsOfUtc);Assert.Equal(21,corrected.HistoryPositionSequence);
        Assert.Equal(original.AsOfUtc,corrected.AsOfUtc);Assert.Equal(original.UnrealizedPnl,corrected.UnrealizedPnl);
        Assert.All(corrected.Legs,l=>Assert.Equal(50,l.CashMultiplier));
        Assert.Equal(-2117.60m,StrategyPositionHistoryProjection.EnrichPosition(corrected,trade).HistoryValuation!.NetPnl);
    }
    [Theory]
    [InlineData("partial")][InlineData("wrong-contract")][InlineData("duplicate-fill")]
    public void IncompleteOrConflictingRetainedExecutionCannotRecreateExposure(string fault)
    {
        var source=Original();var fills=source.OrderExecutionDefinition.Fills.ToArray();
        if(fault=="wrong-contract")fills[0]=fills[0] with{ContractId="wrong"};
        if(fault=="duplicate-fill")fills[1]=fills[1] with{ExecutionFillId=fills[0].ExecutionFillId};
        source=source with{OrderExecutionDefinition=source.OrderExecutionDefinition with{Fills=fills,
            Status=fault=="partial"?OrderExecutionStatus.PartiallyFilled:OrderExecutionStatus.Filled}};
        Assert.Throws<InvalidDataException>(()=>HistoricalOptionAccountRecovery.RestoreTrade(source,1101));
    }

    [Fact]
    public void RestoredExpiredTradeUsesQualifiedFixingAndZeroPostExpiryDailyChange()
    {
        var source=Original();var conventions=new[]{ExpiryFixingTestScenario.Convention(8450,true),ExpiryFixingTestScenario.Convention(8400,true),
            ExpiryFixingTestScenario.Convention(7700),ExpiryFixingTestScenario.Convention(7650)};
        var execution=source.OrderExecutionDefinition;var component=execution.Components[0];
        var legs=component.Legs.Select((l,i)=>l with{ContractId=conventions[i].ContractId,ContractKey=conventions[i].ContractId,
            Strike=conventions[i].Strike,PutCall=(byte)(i<2?1:2)}).ToArray();
        source=source with{OrderExecutionDefinition=execution with{Components=[component with{Legs=legs}],
            Fills=execution.Fills.Select((f,i)=>f with{ContractId=legs[i].ContractId}).ToArray()}};
        var trade=HistoricalOptionAccountRecovery.RestoreTrade(source,1101);
        var date=new DateOnly(2026,11,27);var quotes=conventions.Select(c=>ExpiryFixingTestScenario.Quote(c,date).Quote).ToArray();
        var restored=HistoricalOptionAccountRecovery.RestoreExpiredPosition(trade,date,quotes);
        Assert.True(restored.IsOpen);Assert.Equal(StrategyPositionPhase.EndOfDay,restored.Phase);Assert.Equal(date,restored.LatestSealedValueDate);
        Assert.Equal(-50m,restored.MarketValue);Assert.Equal(-36.95m,restored.UnrealizedPnl);
        Assert.Equal(0m,restored.DailyPnl);Assert.Equal(-1850.10m,StrategyPositionHistoryProjection.EnrichPosition(restored,trade).HistoryValuation!.NetPnl);
        Assert.Equal(quotes,restored.EndOfDayClosingQuotes);
        Assert.Equal(restored.AsOfUtc,restored.HistoryAsOfUtc);Assert.Equal(2,restored.HistoryPositionSequence);
        Assert.NotEqual(trade.EstablishedAtUtc,restored.HistoryAsOfUtc);
        Assert.Throws<InvalidOperationException>(()=>HistoricalOptionAccountRecovery.RestoreExpiredPosition(trade,date,quotes[..3]));
    }

    [Fact]
    public void RecoveredProofIdentityMatchesThePersistedBytesAfterJsonPlanReload()
    {
        var quote=ExpiryFixingTestScenario.Quote(ExpiryFixingTestScenario.Convention()).Quote;
        var loaded=JsonConvert.DeserializeObject<StoredPositionClosingQuote>(JsonConvert.SerializeObject(quote))!;
        var identified=HistoricalOptionAccountRecovery.IdentifyRecoveredQuote(loaded);
        Assert.Equal(loaded.MarkPrice,identified.MarkPrice);Assert.Equal(loaded.SourceArchiveSha256,identified.SourceArchiveSha256);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(MessagePackBinarySerializer.Shared.Serialize(identified with{EvidenceId=string.Empty}))),identified.EvidenceId);
        Assert.Equal(identified,HistoricalOptionAccountRecovery.IdentifyRecoveredQuote(identified));
        Assert.True(identified.ExpiryFixing!.Covers(identified,ExpiryFixingTestScenario.Boundary));
    }
}
