using TomasAI.IFM.Application.Backtesting.Control;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.UnitTests.Control;
public sealed class BacktestingResidentModeledCostTests
{
 [Fact]public void FilledSummaryAndSavedMetadataKeepActualFeesSeparateFromModeledSlippage()
 {
  var id=Guid.NewGuid();var op=Guid.NewGuid();var at=new DateTime(2026,11,9,14,33,0,DateTimeKind.Utc);
  BacktestingResidentFinancialReceipt Receipt(string effect,string receipt,int? qty=null,decimal? price=null,decimal? fee=null)=>new(id,1,effect,receipt,null,op,"order",qty,price,fee,at);
  var fill=Receipt("Execution","fill",1,7469.50m);
  var fee=Receipt("Commission","fee",fee:2.24m)with{ModeledExecutionCostUsd=12.50m,ModeledExecutionCostProfile="Research.IBKR.LegacyDateFees.OneTickPerSide.SeparateCost.v1"};
  var status=Receipt("OpeningOrderFilled","status");
  var view=new BacktestingResidentFinancialView(Guid.NewGuid(),Guid.NewGuid(),1,1,1,at,"paper","USD",100000,100100,"Flat",0,true,true,[fill,fee,status]);
  var result=BacktestingResidentFinancialReceiptProjection.Complete(view)!;
  var summary=result.Receipts.Single(r=>r.Effect=="OpeningOrderFilled");
  Assert.Equal(2.24m,summary.Commission);Assert.Equal(12.50m,summary.ModeledExecutionCostUsd);Assert.Equal(fee.ModeledExecutionCostProfile,summary.ModeledExecutionCostProfile);
  Assert.Equal(2.24m,result.TransactionFeesUsd);Assert.Equal(12.50m,result.ModeledExecutionCostUsd);Assert.Equal(100m,result.NetRealizedPnlUsd);Assert.Equal(114.74m,result.GrossRealizedPnlUsd);
  Assert.Equal(result,BacktestingResidentFinancialReceiptProjection.Complete(result));
 }
}
