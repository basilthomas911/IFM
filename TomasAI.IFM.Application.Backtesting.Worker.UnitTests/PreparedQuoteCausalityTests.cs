using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Worker.Trading;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Worker.UnitTests;
public sealed class PreparedQuoteCausalityTests
{
 static readonly BacktestingPreparedProvenance Provenance=new("ActualBook",new string('a',64),"OriginalMbp10.v1",false,"OriginalReceiveNs");
 static BacktestingPreparedQuotePublication Quote=>new(12,100,110,120,42,7500,7500.25m,3,4,56,1);
 static BacktestingPreparedReplayRecord Row(BacktestingPreparedQuotePublication? q,bool bound=true)=>new(1,1000,125,126,130,42,BacktestingPreparedReplayKind.Trade,null,1,[],[],Provenance){QuoteChannelBound=bound,QuoteObservation=q};
 [Fact]public void CursorNeverLooksAheadOrRefreshesActualQuoteTime(){var q=Quote;var cursor=new BacktestingPreparedQuoteCursor(new(Provenance,[q]));Assert.Null(cursor.At(119));Assert.Same(q,cursor.At(120));Assert.Same(q,cursor.At(999));Assert.Equal(100,cursor.At(1000)!.EventNs);}
 [Fact]public void DuplicateCutsKeepIdentityAndFreshRunOwnsItsCursor(){var q=Quote;var source=new BacktestingPreparedQuoteSource(Provenance,[q]);var a=new BacktestingPreparedQuoteCursor(source);Assert.Same(a.At(130),a.At(130));Assert.Null(new BacktestingPreparedQuoteCursor(source).At(119));Assert.Throws<InvalidOperationException>(()=>a.At(129));}
 [Fact]public void InvalidLatestReplacesPreviouslyValidQuote(){var q=Quote;var bad=q with{OriginalOrdinal=13,EventNs=140,ReceiveNs=141,AvailableNs=142,Bid=7501,Ask=7500};var c=new BacktestingPreparedQuoteCursor(new(Provenance,[q,bad]));Assert.Same(q,c.At(141));Assert.Same(bad,c.At(142));Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(bad) with{AvailableNs=150}));}
 [Fact]public void AttachedTradeQuoteKeepsOriginalIdentityAndTimestamp(){var q=Quote;var row=Row(q);Assert.Equal(BacktestingPreparedReplayKind.Trade,row.Kind);var actual=BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(row);Assert.Same(q,actual);Assert.Equal(100,actual!.EventNs);Assert.Equal(56,actual.ProviderSequence);Assert.NotEqual(row.EventNs,actual.EventNs);}
 [Fact]public void NoQuoteNoFabricatedTradePrice(){Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(null)));Assert.Null(new BacktestingPreparedQuoteCursor(null).At(100));}
 [Fact]public void FutureOrWrongInstrumentOrOffGridQuoteCannotReachEmulator(){var q=Quote;Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(q with{AvailableNs=131})));Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(q with{InstrumentId=43})));Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(q with{Ask=7500.1m})));}
 [Fact]public void OptionalChannelDefaultPreservesPriorV2Route(){Assert.Null(BacktestingPreparedRamFinancialSourceOwner.PreparedQuoteForEmulator(Row(Quote,false)));var json=System.Text.Json.JsonSerializer.Serialize(Row(null,false));Assert.DoesNotContain("QuoteObservation",json);Assert.DoesNotContain("QuoteChannelBound",json);}
}
