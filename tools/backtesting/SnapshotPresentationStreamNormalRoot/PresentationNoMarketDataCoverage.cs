using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
namespace Ifm.SnapshotPresentationStreamNormalRoot;
/// <summary>No feed/quote/history/current-contract readiness. Actual OTR and exact contract queries still use normal readonly SQL.</summary>
internal sealed class PresentationNoMarketDataCoverage: IAsyncDisposable
{
 public RustMarketDataApi Api {get;}
 public PresentationNoMarketDataCoverage(TimeProvider clock)=>Api=new(new NoneApplication(clock),new NoneHistory(clock),MarketDataRecoveryOwnership.FileReplay);
 sealed class NoneApplication(TimeProvider clock):ReplayApplicationServicesBase,IReplayClockBinding{public TimeProvider BusinessClock=>clock;}
 sealed class NoneHistory(TimeProvider clock):ReplayHostServicesBase,IReplayClockBinding{public TimeProvider BusinessClock=>clock;}
 public ValueTask DisposeAsync()=>Api.DisposeAsync();
}


