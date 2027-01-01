using System.Collections.Immutable;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.Common;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.FuturesBbSignal;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentPresentationTests
{
 [Fact]public void SelectsOnlyAvailableOutlookAndLatestDailyBandsWithoutFutureOrPriorCaseLeak()
 {
  var date=new DateOnly(2026,11,9);
  var first=new MarketOutlookReadModel{ContractId="ES20261218",ValueDate=date,FiveMinuteEmaState="StronglyBullish"};
  var future=first with{FiveMinuteEmaState="StronglyBearish"};
  FuturesBbSignalReadModel Band(DateOnly d,decimal price)=>new(){Metadata=new(){ValueDate=d},Price=price};
  var source=new BacktestingPreparedPresentationHistory(new("source",new string('a',64),"normal calculators",false,""),
   [new(100,first),new(300,future)],
   [new(1,Band(date.AddDays(-1),7400)),new(100,Band(date,7460)),new(300,Band(date,7500)),new(400,Band(date.AddDays(1),7600))]);
  var current=BacktestingResidentDisplayProjection.PresentationAt(source,200,date);
  Assert.Same(first,current.Outlook);Assert.Equal(new[]{7400m,7460m},current.Bollinger.Select(x=>x.Price));
  var later=BacktestingResidentDisplayProjection.PresentationAt(source,500,date);
  Assert.Same(future,later.Outlook);Assert.Equal(new[]{7400m,7500m},later.Bollinger.Select(x=>x.Price));
  Assert.Null(BacktestingResidentDisplayProjection.PresentationAt(source,200,date.AddDays(1)).Outlook);
  Assert.Null(BacktestingResidentDisplayProjection.PresentationAt(null,200,date).Outlook);
  Assert.Empty(BacktestingResidentDisplayProjection.PresentationAt(source,null,date).Bollinger);
 }
 [Fact]public void DailyChartRetainsNormalLatestFortyValueDates()
 {
  var date=new DateOnly(2026,11,9);
  var source=new BacktestingPreparedPresentationHistory(new("source",new string('a',64),"normal calculators",false,""),[],
   Enumerable.Range(0,60).Select(i=>new BacktestingPreparedBollingerObservation(i+1,new(){Metadata=new(){ValueDate=date.AddDays(i-59)},Price=7000+i})).ToImmutableArray());
  var current=BacktestingResidentDisplayProjection.PresentationAt(source,100,date);
  Assert.Equal(40,current.Bollinger.Length);Assert.Equal(date.AddDays(-39),current.Bollinger[0].Metadata.ValueDate);Assert.Equal(date,current.Bollinger[^1].Metadata.ValueDate);
 }
}
