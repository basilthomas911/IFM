using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Framework.TradeBroker.Contracts;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
public sealed class ResearchIbkrPolicyRecipeTests
{
 static ResearchPolicyRecipe Synthetic()=>new(ResearchPolicyRecipe.Model,new('a',64),1,2,.05m,2m,2,100000m,new EsDailyPortfolioParameterSet{AccountAlias="RESEARCH",MaximumContracts=1});
 [Theory][InlineData("2026-06-30","4.50")][InlineData("2026-07-01","4.48")][InlineData("2026-11-09","4.48")]
 public void Explicit_research_version_accepts_only_date_effective_frozen_fee(string dateText,string feeText)
 {
  var date=DateOnly.Parse(dateText);var fee=decimal.Parse(feeText,System.Globalization.CultureInfo.InvariantCulture);
  var recipe=Synthetic() with{RecipeId=ResearchPolicyRecipe.ResearchIbkrModel,ResearchCostProfileVersion=ResearchIbkrCostProfile.Version,
    ResearchSessionDate=date,FuturesRoundTripCommissionUsd=fee};
  recipe.Validate(date);
  Assert.Throws<InvalidDataException>(()=>recipe.Validate(date.AddDays(1)));
  Assert.Throws<InvalidDataException>(()=>(recipe with{FuturesRoundTripCommissionUsd=2m}).Validate(date));
  Assert.Throws<InvalidDataException>(()=>(recipe with{ResearchCostProfileVersion=null}).Validate(date));
  Assert.Throws<InvalidDataException>(()=>(recipe with{ResearchSessionDate=null}).Validate(date));
  Assert.Throws<InvalidDataException>(()=>(recipe with{FuturesExecutionAllowanceTicks=0}).Validate(date));
 }
 [Fact] public void Original_synthetic_policy_is_preserved_and_cannot_silently_accept_broker_fees()
 {
  var original=Synthetic();original.Validate();
  Assert.Throws<InvalidDataException>(()=>(original with{FuturesRoundTripCommissionUsd=4.48m}).Validate());
  Assert.Throws<InvalidDataException>(()=>(original with{ResearchCostProfileVersion=ResearchIbkrCostProfile.Version,ResearchSessionDate=new(2026,11,9)}).Validate());
  Assert.Throws<InvalidDataException>(()=>(original with{RecipeId="unknown"}).Validate());
 }
}
