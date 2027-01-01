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
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.Domain.MarketData.Shared.Commands;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Shared.EventModelActor;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
namespace Ifm.SnapshotFinancialNormalRoot;
public sealed record FinancialDefinitionImport(int Version,DateOnly ValueDate,string Contract,string ProviderSymbol,uint Instrument,ushort Publisher,WorkerPinnedFile Original,ReplayDefinitionSource Prepared,WorkerPinnedFile NativeExecutable){
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public bool? OnTheRun{get;init;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public bool? Rollover{get;init;}
}
public sealed record FinancialDefinitionImportReceipt(string Contract,DateOnly ValueDate,DateTimeOffset AsOfUtc,int OriginalRows,int ExcludedFutureRows,int ExactSelectedRows,InstrumentDefinitionSnapshot ActualSnapshot,int ActualFuturesProducts,string ActualContractEvidenceId,StackProcessIdentity ActualNativeProcess,WorkerPinnedFile OriginalDefinition,ReplayDefinitionSource PreparedDefinition,bool FinancialReady=false)
{public Guid ActualCommandId{get;init;}public long ActualCatalogRevision{get;init;}public bool ActualOnTheRun{get;init;}public bool ActualRollover{get;init;}public string PublicationClassification=>"FreshNormalPublication.ModeledAtDeclaredPreparationClock";}
public sealed partial class FinancialRootFacade
{
 readonly object financialDefinitionGate=new();Task<FinancialDefinitionImportReceipt>? definitionsImport;FinancialDefinitionImport? definitionsImportInput;
 public async Task<FinancialDefinitionImportReceipt> ImportActualDefinitionsAsync(FinancialDefinitionImport input,BacktestingFileReplayProcess actualNative,CancellationToken token)
 {
  await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);FinancialDefinitionImportRules.Validate(input);if(input.Contract!=invocation.Subject.Contract)throw new InvalidDataException("FINANCIAL.DEFINITION.CONTRACT_SCOPE_REQUIRED");ArgumentNullException.ThrowIfNull(actualNative);
  if(actualNative.Generation!=invocation.Subject.ClockGeneration||!actualNative.IsProcessRunning||startup is not{IsCompletedSuccessfully:true}||actors?.IsReady!=true)throw new InvalidDataException("PREPARED.ROOT.STARTED_ORIGINAL_NATIVE_AND_METADATA_ACTORS_REQUIRED");
  if(!string.Equals(Path.GetFullPath(actualNative.ProcessIdentity.ExecutablePath),Path.GetFullPath(input.NativeExecutable.Path),StringComparison.OrdinalIgnoreCase)||new StackProcessInspector().Inspect(actualNative.ProcessIdentity)!=ProcessIdentityStatus.Live)
   throw new InvalidDataException("PREPARED.ROOT.ACTUAL_NATIVE_PROJECTION_OWNER_REQUIRED");
  Task<FinancialDefinitionImportReceipt> work;lock(financialDefinitionGate){if(definitionsImport is not null)throw new InvalidOperationException("FINANCIAL.ROOT.DEFINITION_IMPORT_ONE_SHOT");definitionsImportInput=input;work=definitionsImport=ImportDefinitionsCoreAsync(input,actualNative,token);}return await work.ConfigureAwait(false);
 }
 async Task<FinancialDefinitionImportReceipt> ImportDefinitionsCoreAsync(FinancialDefinitionImport input,BacktestingFileReplayProcess native,CancellationToken token)
 {
  var calendar=provider.GetRequiredService<TomasAI.IFM.Application.MarketData.Contracts.Historical.IMarketSessionCalendar>();
  if(calendar.GetValueDate(clock.GetUtcNow())!=input.ValueDate)throw new InvalidDataException("PREPARED.ROOT.DEFINITION_VALUE_DATE_NOT_CURRENT");
  await using var original=await HoldDefinitionPinAsync(input.Original,token).ConfigureAwait(false);
  await using var image=await HoldDefinitionPinAsync(input.NativeExecutable,token).ConfigureAwait(false);
  var asOf=clock.GetUtcNow();
  var exact=await owner.RunIoAsync(ct=>ReplayDefinitionPreparation.ReadWithProjectionAsync(native.ProjectDefinition,input.Prepared,asOf,ct),token).ConfigureAwait(false);await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(exact.Definitions.Count is <1 or >4096||exact.Definitions.Any(x=>x.Summary.ContractKind!=ContractKind.Future))throw new InvalidDataException("PREPARED.ROOT.DAILY_FUTURES_DEFINITION_COVERAGE_REQUIRED");
  var selected=exact.Definitions.Where(x=>x.RawSymbol==input.ProviderSymbol&&x.InstrumentId==input.Instrument&&x.PublisherId==input.Publisher).Take(2).ToArray();if(selected.Length!=1)throw new InvalidDataException("PREPARED.ROOT.EXACT_DEFINITION_MAPPING_REQUIRED");
  var model=await owner.RunIoAsync(ct=>{ct.ThrowIfCancellationRequested();return Task.FromResult(native.ProjectFuture(selected[0],input.Contract,null,input.OnTheRun??true,input.Rollover??false));},token).ConfigureAwait(false);await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(model.ContractId!=input.Contract||model.Symbol!="ES"||model.Dataset!=input.Prepared.Dataset||model.MultiplierValue is not>0||model.TickSize is not>0||string.IsNullOrWhiteSpace(model.Currency)||string.IsNullOrWhiteSpace(model.EvidenceId))throw new InvalidDataException("PREPARED.ROOT.ACTUAL_PROJECTED_ECONOMICS_REQUIRED");
  var db=provider.GetRequiredService<IDbContextFactory>();
  if(await owner.RunIoAsync(ct=>db.SecuritiesDb.GetFuturesContractAsync(model.ContractId,ct),token).ConfigureAwait(false)is not null)throw new InvalidDataException("FINANCIAL.DEFINITION.FRESH_CONTRACT_REQUIRED");
  var beforeRevision=await owner.RunIoAsync(ct=>db.SecuritiesDb.ReadCatalogRevisionAsync(SecuritiesCatalogStreams.Futures,ct),token).ConfigureAwait(false);
  var command=CreateActualDefinitionCommand(invocation.Subject.RunId,invocation.Subject.ControlGeneration,model);MessageOrigins.Capture(command,clock);
  var accepted=await owner.RunIoAsync(async ct=>await provider.GetRequiredService<IActorService>().RequestAsync<AddFuturesContractCommand,FuturesContractId>(command,ct),token).ConfigureAwait(false);
  if(!accepted.Success)throw new InvalidDataException("FINANCIAL.DEFINITION.NORMAL_ADD_REJECTED:"+accepted.ErrorMessage);
  long committedRevision;
  using(var wait=CancellationTokenSource.CreateLinkedTokenSource(token))
  {
   wait.CancelAfter(TimeSpan.FromSeconds(Math.Min(owner.Profile.IoSeconds,30)));
   while(true)
   {
    wait.Token.ThrowIfCancellationRequested();await RequireActualFinancialFrameWorkAsync(wait.Token).ConfigureAwait(false);
    var sourceCommitted=await owner.RunIoAsync(_=>db.ActorEventSourceDb.HasEventForCommandAsync(command.CommandId),wait.Token).ConfigureAwait(false);
    committedRevision=await owner.RunIoAsync(ct=>db.SecuritiesDb.ReadCatalogRevisionAsync(SecuritiesCatalogStreams.Futures,ct),wait.Token).ConfigureAwait(false);
    var projected=await owner.RunIoAsync(ct=>db.SecuritiesDb.GetFuturesContractAsync(model.ContractId,ct),wait.Token).ConfigureAwait(false);
    if(sourceCommitted&&committedRevision>beforeRevision&&projected==model)break;
    await Task.Delay(25,wait.Token).ConfigureAwait(false);
   }
  }
  var store=provider.GetRequiredService<IInstrumentDefinitionStore>();
  // Capacity options only; the real refresh reads this dataset from the held provider and starts no feed.
  var options=new DatabentoMarketDataRuntimeOptions{FeedOptions=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.SyntheticCi,input.Prepared.Dataset),Contracts=[],TradeStrategySymbolDatasets=[input.Prepared.Dataset]};
  using var refresh=new InstrumentDefinitionRefresh(new HeldExactDefinitionProvider(exact),store,options,clock);
  var snapshot=await owner.RunIoAsync(ct=>refresh.RefreshAsync(ct),token).ConfigureAwait(false);await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  var read=await owner.RunIoAsync(ct=>store.GetSnapshotAsync(ct),token).ConfigureAwait(false);
  var products=await owner.RunIoAsync(ct=>store.GetProductsAsync(snapshot.Id,TradeStrategyFamilyType.Futures,ct),token).ConfigureAwait(false);
  var contract=await owner.RunIoAsync(ct=>db.SecuritiesDb.GetFuturesContractAsync(input.Contract,ct),token).ConfigureAwait(false);await RequireActualFinancialFrameWorkAsync(token).ConfigureAwait(false);
  if(read is null||read.Id!=snapshot.Id||read.CompletedUtc!=snapshot.CompletedUtc||read.RecordCount!=snapshot.RecordCount||!read.Datasets.SequenceEqual(snapshot.Datasets)||products.Count==0||!products.Any(p=>p.Symbol==model.Symbol&&p.Currency==model.Currency)||contract?.EvidenceId!=model.EvidenceId)throw new InvalidDataException("PREPARED.ROOT.ACTUAL_DEFINITION_PUBLICATION_READBACK_REQUIRED");
  return new(input.Contract,input.ValueDate,asOf,exact.SourceDefinitions,exact.FutureDefinitions,exact.Definitions.Count,snapshot,products.Count,model.EvidenceId,native.ProcessIdentity,input.Original,input.Prepared){ActualCommandId=command.CommandId,ActualCatalogRevision=committedRevision,ActualOnTheRun=model.OnTheRun,ActualRollover=model.Rollover};
 }
 internal static AddFuturesContractCommand CreateActualDefinitionCommand(Guid run,long generation,FuturesContractV3ReadModel model)
 {
  if(run==Guid.Empty||generation<1||string.IsNullOrWhiteSpace(model.EvidenceId))throw new InvalidDataException("FINANCIAL.DEFINITION.EXACT_NORMAL_COMMAND_IDENTITY_REQUIRED");
  var bytes=System.Text.Encoding.UTF8.GetBytes($"FinancialDefinitionImport.v1/{run:N}/{generation}/{model.ContractId}/{model.EvidenceId}");
  return new(model){CommandId=new Guid(SHA256.HashData(bytes).AsSpan(0,16)),PostEvents=true,ErrorCode=AddFuturesContractCommand.ErrorId,Subject=new(ActorType.Command,AddFuturesContractCommand.Actor,AddFuturesContractCommand.Verb,model.Id.Format())};
 }
 internal static bool SameDeclaredMembership(FuturesContractV3ReadModel? actual,FinancialDefinitionImport input)
  =>actual is not null&&actual.OnTheRun==(input.OnTheRun??true)&&actual.Rollover==(input.Rollover??false);
 internal static bool SameActualDefinition(FuturesContractV3ReadModel? actual,FuturesContractV3ReadModel expected)
  =>actual is not null&&actual.Id==expected.Id&&actual.EvidenceId==expected.EvidenceId&&actual.Dataset==expected.Dataset&&actual.RawSymbol==expected.RawSymbol&&actual.InstrumentId==expected.InstrumentId&&actual.PublisherId==expected.PublisherId&&actual.Currency==expected.Currency&&actual.Exchange==expected.Exchange&&actual.SecurityType==expected.SecurityType&&actual.MultiplierValue==expected.MultiplierValue&&actual.TickSize==expected.TickSize;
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
