using Microsoft.Extensions.Configuration;

namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;

/// <summary>Configuration identity only; contains no account state, broker connection or financial authority.</summary>
public sealed record EsDailyConfiguredAccountScope(string AccountAlias)
{
    public static EsDailyConfiguredAccountScope FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        // The existing emulator default and explicit configuration key remain unchanged.
        return new(configuration["TradeBroker:Emulator:AccountAlias"] ?? "IFM-EMULATOR-PAPER");
    }
}
