using System.Collections.Immutable;
using System.Security.Cryptography;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Research;
using Xunit;
namespace TomasAI.IFM.Application.Backtesting.Research.Runner.UnitTests;
public sealed class HistoricalScenarioProducerTests
{
 static readonly EsDailyCanonicalLimits Limits=new(128,4*1024*1024,100000);static readonly string Hash=new('a',64);
 static ImmutableArray<EsDailyStrategySnapshot> Snapshots()=>EsDailySnapshotCapture.Capture(new("IndependentResearch","NoExpectedTradeInput",Guid.NewGuid()),null,Limits);
 static HistoricalProducerArtifact Seal(ImmutableArray<EsDailyStrategySnapshot> snapshots)=>HistoricalScenarioProducer.Seal("OwnedCausalProducer",Hash,"Ticks",new("SourceInventory","original-pinned-inventory",Hash),[],[new("Market.Quote",EsDailyHistoricalFieldOriginKind.Absent,[],null,null,"Archived quote not retained.")],snapshots,Limits);
 [Fact]public void ProducerSealsImmutableSourceDescriptorAndClosedScenarioForFourRealSnapshotIdentities(){var snapshots=Snapshots();var artifact=Seal(snapshots);Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(artifact.Bytes.AsSpan())),artifact.Sha256);var ns=new EsDailyNumber(EsDailyNumericType.Int64,"ns","ExplicitLogicalSource",ExactText:"100");var item=HistoricalScenarioProducer.Scenario(artifact,snapshots[0].Identity.GroupId,"source-1",ns,ns with{Unit="ordinal",ExactText="1"},0);var input=EsDailyHistoricalScenarioCodec.Read(item.Input);Assert.Equal(artifact.Sha256,input.ProducerDescriptorSha256);Assert.Equal(EsDailyHistoricalScenarioCodec.GroupHash(snapshots,Limits),input.SnapshotGroupSha256);Assert.False(artifact.Manifest.ClaimsObservedNativePublication);Assert.False(artifact.Manifest.ClaimsObservedMarketAndFinancialParity);Assert.Equal(EsDailyHistoricalScenarioCodec.ProducerReferenceKind,HistoricalScenarioProducer.Reference(artifact,"owned-producer.json").Kind);}
 [Fact]public void ProducerCannotSealMissingPeerOrTamperedSnapshotAsTheOriginalCausalInput(){var snapshots=Snapshots();Assert.Throws<InvalidDataException>(()=>Seal(snapshots.RemoveAt(0)));Assert.Throws<InvalidDataException>(()=>Seal(snapshots.SetItem(0,snapshots[0] with{SnapshotHash=Hash})));}
 [Fact]public void EveryFieldOriginMustKeepAbsenceModelAndObservedEvidenceDistinct(){var snapshots=Snapshots();var original=Seal(snapshots).Manifest;Assert.Throws<InvalidDataException>(()=>EsDailyHistoricalScenarioCodec.ValidateManifest(original with{Fields=[new("Market.Quote",EsDailyHistoricalFieldOriginKind.ExplicitModel,[],null,"missing-model-reference",null)]}));Assert.Throws<InvalidDataException>(()=>EsDailyHistoricalScenarioCodec.ValidateManifest(original with{Fields=[new("Market.Quote",EsDailyHistoricalFieldOriginKind.Absent,[],null,null,null)]}));Assert.Throws<InvalidDataException>(()=>EsDailyHistoricalScenarioCodec.ValidateManifest(original with{ClaimsObservedNativePublication=true}));}
}
