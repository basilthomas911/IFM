using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento.Resiliency;
using TomasAI.IFM.Application.MarketData.Rust.Api;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialSourceContractApi;
/// <summary>Only the two metadata lookups required by the unchanged original-command capture.
/// The owning native projection supplies the definition. Construction proves no market readiness,
/// indicator/history coverage, native process, broker permission or financial authority.</summary>
public sealed class FinancialSourceContractApi:IAsyncDisposable
{
 readonly RustMarketDataApi api;
 public IMarketDataApi Api=>api;
 public const string Scope="OriginalCommandContractOnly.NoMarketReadiness.NoFinancialAuthority";
 public FinancialSourceContractApi(FuturesContractV3ReadModel definition,SnapshotFinancialClock clock)
 {
  if(definition.ContractId is not{Length:10}||!definition.ContractId.StartsWith("ES",StringComparison.Ordinal)||!DateOnly.TryParseExact(definition.ContractId[2..],"yyyyMMdd",out _)||definition.Symbol!="ES"||definition.Dataset!="GLBX.MDP3"||definition.Currency!="USD"||definition.MultiplierValue!=50||definition.TickSize!=.25m||definition.SchemaVersion<1||string.IsNullOrWhiteSpace(definition.EvidenceId))throw new InvalidDataException("FINANCIAL.SOURCE.EXACT_NATIVE_PROJECTED_ES_DEFINITION_REQUIRED");
  api=new(new ContractApplication(definition,clock),new NoHistory(clock),MarketDataRecoveryOwnership.FileReplay);
 }
 public ValueTask DisposeAsync()=>api.DisposeAsync();
 sealed class NoHistory(SnapshotFinancialClock clock):ReplayHostServicesBase,IReplayClockBinding
 {public TimeProvider BusinessClock=>clock;}
 sealed class ContractApplication(FuturesContractV3ReadModel definition,SnapshotFinancialClock clock):ReplayApplicationServicesBase,IReplayClockBinding
 {
  bool disposed;public TimeProvider BusinessClock=>clock;
  public override bool TryGetOnTheRunFuturesContract(string symbol,out FuturesContractV3ReadModel contract)
  {
   ObjectDisposedException.ThrowIf(disposed,this);
   if(symbol=="ES"){contract=definition;return true;}
   contract=null!;return false; // VX/other roots are explicitly absent from this ES-only source profile.
  }
  public override ValueTask DisposeAsync(){disposed=true;return ValueTask.CompletedTask;}
 }
}
