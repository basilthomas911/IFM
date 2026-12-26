using System.Text.Json;
using Ifm.SnapshotNativeJournalOwner;
using TomasAI.IFM.Domain.Reference.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Framework.Serialization;
namespace NativeJournalOwnerTests;
public sealed class ReferenceObservationTests
{
 static readonly EsDailySessionEntityId Session=new(Guid.NewGuid(),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");static readonly NativeJournalInstrumentSource Source=new("GLBX.MDP3",1,10252);
 static PreparedReferenceVersion Prepared()=>PreparedReferenceVersion.Prepare(new FuturesContractV3ReadModel{ContractId=Session.Contract,Symbol="ES",Currency="USD",Multiplier="50",SecurityType="FUT",LastTradeDate=new(2026,12,18),Dataset=Source.Dataset,PublisherId=Source.Publisher,InstrumentId=Source.Instrument,SchemaVersion=1,ReviewState=ReferenceReviewState.Draft});
 static JsonDocument Version(PreparedReferenceVersion p,string? digest=null,string? version=null)=>JsonDocument.Parse(JsonSerializer.Serialize(new{contract_id=p.Reference.ContractId,version=version??p.Reference.Version,digest=digest??p.Reference.Digest,payload="\\x"+Convert.ToHexStringLower(MessagePackBinarySerializer.Shared.Serialize(p.Value)!)}));
 [Fact]public void Actual_compressed_reference_codec_and_normal_digest_are_classified_as_source_only(){var p=Prepared();using var row=Version(p);Assert.True(NativeJournalPostgresObservation.IsReferenceVersion(row.RootElement,Session,Source));}
 [Theory][InlineData("Digest")][InlineData("Version")][InlineData("Instrument")]
 public void Foreign_or_tampered_reference_cannot_be_ignored(string changed){var p=Prepared();using var row=Version(p,changed=="Digest"?new('a',64):null,changed=="Version"?"foreign":null);Assert.False(NativeJournalPostgresObservation.IsReferenceVersion(row.RootElement,Session,changed=="Instrument"?Source with{Instrument=42}:Source));}
 [Theory][InlineData("ifm:ES20261218")][InlineData("provider:GLBX.MDP3:1:10252")]
 public void Both_actual_normal_identity_keys_match_exact_source_tuple(string key){var p=Prepared();using var row=JsonDocument.Parse(JsonSerializer.Serialize(new{identity_key=key,binding=p.Identity}));Assert.True(NativeJournalPostgresObservation.IsReferenceIdentity(row.RootElement,Session,Source));Assert.False(NativeJournalPostgresObservation.IsReferenceIdentity(row.RootElement,Session,Source with{Publisher=2}));}
 [Fact]public void Foreign_identity_key_is_not_permitted_by_a_correct_binding(){var p=Prepared();using var row=JsonDocument.Parse(JsonSerializer.Serialize(new{identity_key="ifm:OTHER",binding=p.Identity}));Assert.False(NativeJournalPostgresObservation.IsReferenceIdentity(row.RootElement,Session,Source));}
}
