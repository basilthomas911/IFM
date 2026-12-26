using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationStreamNormalRoot;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using System.Data.Common;
using NSubstitute;
public sealed class RecordedMetadataImportTests
{
 static readonly string Candidate=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"recorded-metadata.json"));
 static WorkerPinnedFile SymbolOriginal(){var path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"actual-by-symbol.json"));var bytes=File.ReadAllBytes(path);return new(path,bytes.Length,WorkerV2Files.Hash(bytes));}
 [Fact]public void Actual_authored_metadata_roundtrips_and_both_genuine_normal_rows_preserve_all_flags()
 {
  var metadata=WorkerV2Files.ReadJson<PresentationRecordedMetadata>(Candidate,1048576);metadata.Require();var(a,b)=PresentationRecordedMetadataImport.ReadOriginals(metadata,SymbolOriginal());using var x=JsonDocument.Parse(a);using var y=JsonDocument.Parse(b);Assert.True(JsonElement.DeepEquals(x.RootElement,y.RootElement));Assert.True(x.RootElement.GetProperty("ontherun").GetBoolean());Assert.False(x.RootElement.GetProperty("rollover").GetBoolean());Assert.Equal("ES20261218",metadata.Contract);
 }
 [Fact]public void Changed_by_symbol_flag_rejects_even_when_new_file_hash_matches()
 {
  var metadata=WorkerV2Files.ReadJson<PresentationRecordedMetadata>(Candidate,1048576);var source=SymbolOriginal();var json=JsonNode.Parse(File.ReadAllBytes(source.Path))!;json["Tables"]!["ActualNativeFuturesContractBySymbolRows"]![0]!["rollover"]=true;var path=Path.Combine(Path.GetTempPath(),"ifm-ui-original-test-"+Guid.NewGuid().ToString("N")+".json");
  try{File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(json));var bytes=File.ReadAllBytes(path);Assert.Throws<InvalidDataException>(()=>PresentationRecordedMetadataImport.ReadOriginals(metadata,new(path,bytes.Length,WorkerV2Files.Hash(bytes))));}finally{File.Delete(path);}
 }
 sealed class Fence:IPresentationRecordedMetadataImportFence{public int Calls,FailAt=int.MaxValue;public void Require(){if(++Calls>=FailAt)throw new UnauthorizedAccessException("Controlled changed original owner");}}
 sealed class Ports
 {
  public readonly IEnlistedPostgresTransaction Tx=Substitute.For<IEnlistedPostgresTransaction>();public readonly Fence Fence=new();public readonly List<string> Writes=[];public readonly Dictionary<string,string> Rows=[];public Action? AfterRead;
  public Ports(){Tx.QueryAsync<string>(Arg.Any<string>(),Arg.Any<object?[]>(),Arg.Any<Func<DbDataReader,string>>(),Arg.Any<CancellationToken>(),Arg.Any<PostgresQueryTimeout?>()).Returns(c=>{var sql=c.Arg<string>();IReadOnlyList<string> row=Rows.TryGetValue(sql,out var value)?[value]:[];AfterRead?.Invoke();return Task.FromResult(row);});Tx.ExecuteAsync(Arg.Any<string>(),Arg.Any<object?[]>(),Arg.Any<CancellationToken>(),Arg.Any<PostgresQueryTimeout?>()).Returns(c=>{var sql=c.Arg<string>();Writes.Add(sql);var target=sql==PresentationRecordedMetadataImport.InsertContract?PresentationRecordedMetadataImport.ReadContract:sql==PresentationRecordedMetadataImport.InsertBySymbol?PresentationRecordedMetadataImport.ReadBySymbol:throw new InvalidDataException("Undeclared SQL");Rows[target]=(string)c.Arg<object?[]>()[0]!;return Task.FromResult(1);});}
  public Task<PresentationActualMetadataImport> Import(CancellationToken ct=default)=>PresentationRecordedMetadataImport.ImportAsync(Tx,Fence,WorkerV2Files.ReadJson<PresentationRecordedMetadata>(Candidate,1048576),SymbolOriginal(),ct);
 }
 [Fact]public async Task Actual_import_code_only_inserts_two_original_metadata_rows_and_identical_repeat_is_idempotent()
 {
  var f=new Ports();var actual=await f.Import();Assert.Equal(2,f.Writes.Count);Assert.False(actual.StrategyEvaluated);Assert.False(actual.FinancialPermission);Assert.Equal("ES20261218",actual.ActualContract);Assert.All(f.Writes,s=>Assert.StartsWith("INSERT INTO securities.futures_contract",s));await f.Import();Assert.Equal(2,f.Writes.Count);
 }
 [Fact]public async Task Existing_conflicting_metadata_is_not_corrected_or_overwritten(){var f=new Ports();f.Rows[PresentationRecordedMetadataImport.ReadContract]="{}";await Assert.ThrowsAsync<InvalidDataException>(()=>f.Import());Assert.Empty(f.Writes);}
 [Fact]public async Task Original_fence_is_rechecked_after_await_before_any_write(){var f=new Ports();f.Fence.FailAt=2;await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>f.Import());Assert.Empty(f.Writes);}
 [Fact]public async Task Canceled_read_prevents_any_import(){var f=new Ports();using var stop=new CancellationTokenSource();f.AfterRead=stop.Cancel;await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Import(stop.Token));Assert.Empty(f.Writes);}
}
