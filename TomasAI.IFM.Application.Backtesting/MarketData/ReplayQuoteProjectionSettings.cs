using System.Text.Json.Serialization;
using TomasAI.IFM.Application.MarketData.Rust.Publication;

namespace TomasAI.IFM.Application.Backtesting.MarketData;

/// <summary>Optional frozen technical projection settings. Absence always selects
/// original immediate delivery; strategy, costs and source data are unaffected.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplayQuoteProjectionSettings(string PolicyVersion, ushort Capacity)
{
    public void Validate()
    {
        if(PolicyVersion!=ReplayQuoteProjectionPolicy.Version||Capacity is <2 or >512)
            throw new InvalidDataException("REPLAY.QUOTE_PROJECTION_POLICY_UNSUPPORTED");
    }
}
