namespace TomasAI.IFM.Application.MarketData.Storage;

/// <summary>Health of the selected durable raw source owner. The ordinary default remains the native publisher RPC.</summary>
public interface IRawFuturesStorageSourceHealth
{
    Task<bool> IsHealthyAsync(CancellationToken token);
}
