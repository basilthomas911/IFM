using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.RunHostV2.UnitTests;
public sealed class FinancialDispositionTests
{
 [Theory][InlineData(true,true,false,0,true)][InlineData(false,true,false,0,false)][InlineData(true,false,false,0,false)][InlineData(true,true,true,0,false)][InlineData(true,true,false,1,false)]
 public void FinancialReconciledAloneCannotQualifyUnresolvedExposureOrMissingNormalConsumerEvidence(bool subscriptions,bool projections,bool exposure,int pending,bool expected)
 {var value=new WorkerV2FinancialAtCut(2,Guid.NewGuid(),1,new('a',64),new('b',64),null,JsonSerializer.SerializeToElement(new{Reconciled=true}),JsonSerializer.SerializeToElement(new{Journal="retained original"}),true,subscriptions,projections,exposure,pending,true);Assert.Equal(expected,value.Complete);}
}
