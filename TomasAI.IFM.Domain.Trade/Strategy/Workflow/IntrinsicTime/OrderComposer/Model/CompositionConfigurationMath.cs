namespace TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.OrderComposer.Model;
/// <summary>Original outer/variant configuration constraints shared by normal resolution and frozen adapters.</summary>
public static class CompositionConfigurationMath
{
 public static bool BaseAllowed(decimal target,decimal variantTarget,decimal tolerance,decimal variantTolerance,decimal outerTolerance,bool symmetricVariant,bool symmetricRule)=>target==variantTarget&&tolerance<=variantTolerance&&tolerance<=outerTolerance&&(!symmetricVariant||symmetricRule);
 public static bool LegCountAllowed(int legs,int maximum)=>legs<=maximum;
 public static bool ResolvedDeltaAllowed(decimal tolerance,decimal outerTolerance,decimal variantTolerance,decimal target,string bias)=>tolerance<=outerTolerance&&tolerance<=variantTolerance&&(string.Equals(bias,"Balanced",StringComparison.Ordinal)?target==0:string.Equals(bias,"Bullish",StringComparison.Ordinal)?target>0:target<0);
}
