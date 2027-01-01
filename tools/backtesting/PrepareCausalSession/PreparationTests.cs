namespace Ifm.ResearchCausalSnapshots;
internal static class PreparationTests
{
 public static void Run()
 {
  var count=0;void Require(bool v){if(!v)throw new InvalidOperationException("Focused preparation assertion failed.");count++;}
  void Reject(Action a){try{a();}catch(InvalidDataException){count++;return;}throw new InvalidOperationException("Expected preparation rejection.");}
  var winter=PreparationRequest.Ns(new(2026,11,9),new(9,30));var summer=PreparationRequest.Ns(new(2026,7,9),new(9,30));
  Require(CausalIndicators.Utc(winter).Hour==14);Require(CausalIndicators.Utc(summer).Hour==13);Require(PreparationRequest.Ns(new(2026,11,9),new(11,0))-winter==5400_000_000_000);Require(PreparationRequest.Ns(new(2026,11,10),new(9,30))-winter==86400_000_000_000);
  PreparationRequest.ValidateSeed(100,99,100);count++;Reject(()=>PreparationRequest.ValidateSeed(101,99,100));Reject(()=>PreparationRequest.ValidateSeed(100,100,101));
  var provenance=new TomasAI.IFM.Application.Backtesting.Control.BacktestingPreparedProvenance("ActualBook",new string('a',64),"ObservedBook.v1",false,"OriginalReceiveNs");
  var valid=new TomasAI.IFM.Application.Backtesting.Control.BacktestingPreparedQuotePublication(1,50,60,70,1,10,10.25m,2,3,1,1);
  var invalid=valid with{OriginalOrdinal=2,EventNs=80,ReceiveNs=81,AvailableNs=90,Bid=11,Ask=10};
  var cursor=new TomasAI.IFM.Application.Backtesting.Control.BacktestingPreparedQuoteCursor(new(provenance,[valid,invalid]));
  Require(cursor.At(69) is null);Require(ReferenceEquals(cursor.At(70),valid));Require(ReferenceEquals(cursor.At(89),valid));Require(ReferenceEquals(cursor.At(90),invalid));Require(cursor.At(100)!.EventNs==80);
  var rejected=false;try{cursor.At(99);}catch(InvalidOperationException){rejected=true;}Require(rejected);
  Require(new TomasAI.IFM.Application.Backtesting.Control.BacktestingPreparedQuoteCursor(null).At(100) is null);
  Console.WriteLine($"Focused date/window/seed/quote causality checks passed: {count}.");
 }
}
