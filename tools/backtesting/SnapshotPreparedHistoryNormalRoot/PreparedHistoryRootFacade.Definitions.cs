using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.HostLifecycle.StackOwnership;
using TomasAI.IFM.Application.MarketData.Contracts;
using TomasAI.IFM.Application.MarketData.Databento;
using TomasAI.IFM.Application.MarketData.TradeStrategySymbols;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Shared.MarketData.Definitions;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
namespace Ifm.SnapshotPreparedHistoryNormalRoot;
public sealed record PreparedDefinitionImport(int Version,DateOnly ValueDate,string Contract,string ProviderSymbol,uint Instrument,ushort Publisher,WorkerPinnedFile Original,ReplayDefinitionSource Prepared,WorkerPinnedFile NativeExecutable);
public sealed record PreparedDefinitionImportReceipt(string Contract,DateOnly ValueDate,DateTimeOffset AsOfUtc,int OriginalRows,int ExcludedFutureRows,int ExactSelectedRows,InstrumentDefinitionSnapshot ActualSnapshot,int ActualFuturesProducts,string ActualContractEvidenceId,StackProcessIdentity ActualNativeProcess,WorkerPinnedFile OriginalDefinition,ReplayDefinitionSource PreparedDefinition,bool FinancialReady=false)
{public string PublicationClassification=>"FreshNormalPublication.ModeledAtDeclaredPreparationClock";}
public sealed partial class PreparedHistoryRootFacade
{
 Task<PreparedDefinitionImportReceipt>? definitionsImport;
 public Task<PreparedDefinitionImportReceipt> ImportActualDefinitionsAsync(PreparedDefinitionImport input,BacktestingFileReplayProcess actualNative,CancellationToken token)
 {
  Require();PreparedDefinitionImportRules.Validate(input);ArgumentNullException.ThrowIfNull(actualNative);
  if(actualNative.Generation!=admission.ClockGeneration||!actualNative.IsProcessRunning||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidDataException("PREPARED.ROOT.STARTED_ORIGINAL_NATIVE_AND_METADATA_ACTORS_REQUIRED");
  if(!string.Equals(Path.GetFullPath(actualNative.ProcessIdentity.ExecutablePath),Path.GetFullPath(input.NativeExecutable.Path),StringComparison.OrdinalIgnoreCase)||new StackProcessInspector().Inspect(actualNative.ProcessIdentity)!=ProcessIdentityStatus.Live)
   throw new InvalidDataException("PREPARED.ROOT.ACTUAL_NATIVE_PROJECTION_OWNER_REQUIRED");
  lock(lifecycleGate){if(definitionsImport is not null)throw new InvalidOperationException("PREPARED.ROOT.DEFINITION_IMPORT_ONE_SHOT");return definitionsImport=ImportDefinitionsCoreAsync(input,actualNative,token);}
 }
 async Task<PreparedDefinitionImportReceipt> ImportDefinitionsCoreAsync(PreparedDefinitionImport input,BacktestingFileReplayProcess native,CancellationToken token)
 {
  var calendar=provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>();
  if(calendar.GetValueDate(clock.GetUtcNow())!=input.ValueDate)throw new InvalidDataException("PREPARED.ROOT.DEFINITION_VALUE_DATE_NOT_CURRENT");
  await using var original=await HoldDefinitionPinAsync(input.Original,token).ConfigureAwait(false);
  await using var image=await HoldDefinitionPinAsync(input.NativeExecutable,token).ConfigureAwait(false);
  var asOf=clock.GetUtcNow();
  var exact=await owner.RunIoAsync(ct=>ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,input.Prepared,asOf,ct),token).ConfigureAwait(false);Require();
  if(exact.Definitions.Count is <1 or >4096||exact.Definitions.Any(x=>x.Summary.ContractKind!=ContractKind.Future))throw new InvalidDataException("PREPARED.ROOT.DAILY_FUTURES_DEFINITION_COVERAGE_REQUIRED");
  var selected=exact.Definitions.Where(x=>x.RawSymbol==input.ProviderSymbol&&x.InstrumentId==input.Instrument&&x.PublisherId==input.Publisher).Take(2).ToArray();if(selected.Length!=1)throw new InvalidDataException("PREPARED.ROOT.EXACT_DEFINITION_MAPPING_REQUIRED");
  var model=await owner.RunIoAsync(ct=>{ct.ThrowIfCancellationRequested();return Task.FromResult(native.ProjectFuture(selected[0],input.Contract,null,true,false));},token).ConfigureAwait(false);Require();
  if(model.ContractId!=input.Contract||model.Symbol!="ES"||model.Dataset!=input.Prepared.Dataset||model.MultiplierValue is not>0||model.TickSize is not>0||string.IsNullOrWhiteSpace(model.Currency)||string.IsNullOrWhiteSpace(model.EvidenceId))throw new InvalidDataException("PREPARED.ROOT.ACTUAL_PROJECTED_ECONOMICS_REQUIRED");
  var db=provider.GetRequiredService<IDbContextFactory>();await owner.RunIoAsync(async ct=>{ct.ThrowIfCancellationRequested();await db.SecuritiesDb.InsertFuturesContractAsync(model).ConfigureAwait(false);return true;},token).ConfigureAwait(false);
  var store=provider.GetRequiredService<IInstrumentDefinitionStore>();
  // Capacity options only; the real refresh reads this dataset from the held provider and starts no feed.
  var options=new DatabentoMarketDataRuntimeOptions{FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.SyntheticCi,input.Prepared.Dataset),Contracts=[],TradeStrategySymbolDatasets=[input.Prepared.Dataset]};
  using var refresh=new InstrumentDefinitionRefresh(new HeldExactDefinitionProvider(exact),store,options,clock);
  var snapshot=await owner.RunIoAsync(ct=>refresh.RefreshAsync(ct),token).ConfigureAwait(false);Require();
  var read=await owner.RunIoAsync(ct=>store.GetSnapshotAsync(ct),token).ConfigureAwait(false);
  var products=await owner.RunIoAsync(ct=>store.GetProductsAsync(snapshot.Id,TradeStrategyFamilyType.Futures,ct),token).ConfigureAwait(false);
  var contract=await owner.RunIoAsync(ct=>db.SecuritiesDb.GetFuturesContractAsync(input.Contract,ct),token).ConfigureAwait(false);Require();
  if(read is null||read.Id!=snapshot.Id||read.CompletedUtc!=snapshot.CompletedUtc||read.RecordCount!=snapshot.RecordCount||!read.Datasets.SequenceEqual(snapshot.Datasets)||products.Count==0||!products.Any(p=>p.Symbol==model.Symbol&&p.Currency==model.Currency)||contract?.EvidenceId!=model.EvidenceId)throw new InvalidDataException("PREPARED.ROOT.ACTUAL_DEFINITION_PUBLICATION_READBACK_REQUIRED");
  return new(input.Contract,input.ValueDate,asOf,exact.SourceDefinitions,exact.FutureDefinitions,exact.Definitions.Count,snapshot,products.Count,model.EvidenceId,native.ProcessIdentity,input.Original,input.Prepared);
 }
 async Task<FileStream> HoldDefinitionPinAsync(WorkerPinnedFile pin,CancellationToken token)
 {
  WorkerV2Files.RequireSafePath(pin.Path);var held=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
  try
  {
   if(pin.Bytes is <1 or >536870912||held.Length!=pin.Bytes)throw new InvalidDataException("PREPARED.ROOT.DEFINITION_PIN_BOUND");
   var digest=await owner.RunIoAsync(async ct=>{using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var bytes=new byte[65536];int n;while((n=await held.ReadAsync(bytes,ct).ConfigureAwait(false))!=0)sha.AppendData(bytes,0,n);return Convert.ToHexStringLower(sha.GetHashAndReset());},token).ConfigureAwait(false);
   if(digest!=pin.Sha256)throw new InvalidDataException("PREPARED.ROOT.DEFINITION_PIN_CHANGED");return held;
  }
  catch{await held.DisposeAsync().ConfigureAwait(false);throw;}
 }
 sealed class HeldExactDefinitionProvider(ReplayPreparedDefinitions actual):IInstrumentDefinitionProvider
 {
  public async IAsyncEnumerable<ExactInstrumentDefinition> ReadLatestAsync(string dataset,[EnumeratorCancellation]CancellationToken cancellationToken=default)
  {if(dataset!=actual.Definitions[0].Dataset)throw new InvalidDataException("PREPARED.ROOT.HELD_DEFINITION_DATASET_CHANGED");foreach(var row in actual.Definitions){cancellationToken.ThrowIfCancellationRequested();yield return row;}await Task.CompletedTask;}
 }
}
