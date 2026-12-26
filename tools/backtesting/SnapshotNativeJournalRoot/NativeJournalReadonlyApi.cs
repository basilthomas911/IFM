using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotNativeJournalRoot;
/// <summary>Uses the genuine native read-model adapter and typed Rust API. Every Host operation stays
/// explicit NoCoverage: this source-only profile has no indicator/history/preparation model.</summary>
public sealed class NativeJournalReadonlyApi:IAsyncDisposable
{
 readonly ReplayFuturesApplicationServices application;readonly RustMarketDataApi api;
 public IMarketDataApi Api=>api;
 public NativeJournalReadonlyApi(FuturesContractV3ReadModel actualDefinition,uint originalInstrument,ReplayMarketState actualMarket,
  ReplayTimeProvider clock,TimeSpan maximumQuoteAge,int actualNativeProcessId,Func<bool> actualNativeIsRunning,DatasetWorkerAdmissionRegistry admissions,DatasetWorkerAdmission actualAdmission)
 {
  if(actualNativeProcessId<=0||!actualNativeIsRunning())throw new InvalidDataException("NATIVE.JOURNAL.ACTUAL_NATIVE_PROCESS_REQUIRED");
  application=new(new Dictionary<string,FuturesContractV3ReadModel>{{actualDefinition.ContractId,actualDefinition}},new Dictionary<string,uint>{{actualDefinition.ContractId,originalInstrument}},actualMarket,clock,actualMarket.CaptureReadCut().ValueDate,maximumQuoteAge,new Dictionary<string,int>{{actualDefinition.Dataset!,actualNativeProcessId}},_=>actualNativeIsRunning());
  application.BindDatasetAdmission(admissions,actualAdmission);
  api=new(application,new NoHistory(clock),MarketDataRecoveryOwnership.FileReplay);
 }
 public Task StartAsync(DateOnly date,CancellationToken token)=>api.StartAsync(date,cancellationToken:token);
 public ValueTask DisposeAsync()=>api.DisposeAsync();
 sealed class NoHistory(ReplayTimeProvider clock):ReplayHostServicesBase,IReplayClockBinding{public TimeProvider BusinessClock=>clock;}
}

