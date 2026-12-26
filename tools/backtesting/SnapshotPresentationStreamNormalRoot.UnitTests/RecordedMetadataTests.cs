using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotPresentationStreamNormalRoot;
using NSubstitute;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Domain.MarketData.Shared.Queries;
using TomasAI.IFM.Domain.MarketData.Query;
using TomasAI.IFM.Domain.MarketData.Securities.FuturesContract.Query;
public sealed class RecordedMetadataTests
{
 static byte[] Original()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"actual-native-definition.json"));
 [Fact]public void ActualStoppedNormalProjectionUsesUnchangedProductionReferenceCodec(){var model=PresentationRecordedDefinitionSource.Decode(Original());Assert.Equal("ES20261218",model.ContractId);Assert.Equal("ES",model.Symbol);Assert.Equal("GLBX.MDP3",model.Dataset);Assert.Equal(10252U,model.InstrumentId);Assert.Equal((ushort)1,model.PublisherId);Assert.True(model.MultiplierValue==50);Assert.Equal(.25m,model.TickSize);Assert.True(model.OnTheRun);Assert.False(model.Rollover);Assert.NotEmpty(model.EvidenceId!);}
 [Fact]public void OriginalPayloadCannotBePairedWithAlteredLegacyContractFlag(){var json=JsonNode.Parse(Original())!;json["Tables"]!["ActualNativeFuturesContractRows"]![0]!["rollover"]=true;Assert.Throws<InvalidDataException>(()=>PresentationRecordedDefinitionSource.Decode(JsonSerializer.SerializeToUtf8Bytes(json)));}
 [Fact]public void SourceRosterCannotSilentlySelectAnotherContract(){var json=JsonNode.Parse(Original())!;var rows=json["Tables"]!["ActualNativeFuturesContractRows"]!.AsArray();rows.Add(rows[0]!.DeepClone());Assert.Throws<InvalidDataException>(()=>PresentationRecordedDefinitionSource.Decode(JsonSerializer.SerializeToUtf8Bytes(json)));}
 [Fact]public async Task ActualNormalMarketSessionHandlerUsesDeclaredClockAndRealCalendar(){const long ns=1793802600000000037;var clock=new RecordedPresentationClock(ns);var authority=new FuturesMarketSessionAuthority(clock);var result=await new GetMarketSessionQuery().ExecuteAsync(authority);Assert.Equal(clock.GetUtcNow().UtcDateTime,result.AsOfUtc);Assert.True(result.Revision>0);Assert.Equal(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),result.OperationalValueDate);}
 [Fact]public async Task ActualContractHandlerUsesNormalReadonlyRepositoryPortWithoutFlagRewrite(){var model=PresentationRecordedDefinitionSource.Decode(Original());var db=Substitute.For<IDbContextFactory>();var securities=Substitute.For<ISecuritiesDbContext>();db.SecuritiesDb.Returns(securities);securities.GetOnTheRunFuturesContractAsync("ES",Arg.Any<CancellationToken>()).Returns(model);var result=await new GetOnTheRunFuturesContractQuery{Symbol="ES"}.ExecuteAsync(db);Assert.Same(model,result);await securities.Received(1).GetOnTheRunFuturesContractAsync("ES",Arg.Any<CancellationToken>());Assert.False(result!.Rollover);}
 [Fact]public void ClosedRegistryContainsOnlyFourGenuineQueryActors(){var registry=new PresentationStreamQueryActorRegistry();Assert.Equal(4,registry.ActorTypes.Length);Assert.All(registry.ActorTypes,t=>Assert.Contains("QueryActor",t.GenericTypeArguments[0].Name));Assert.DoesNotContain(registry.ActorTypes,t=>t.FullName!.Contains("CommandActor"));}
 [Theory][InlineData(1200,12)][InlineData(1201,13)][InlineData(1299,13)]public void OriginalNanosecondsAreCeiledForRecordedData(long ns,long ticks)=>Assert.Equal(DateTimeOffset.UnixEpoch.AddTicks(ticks),new RecordedPresentationClock(ns).GetUtcNow());
}
