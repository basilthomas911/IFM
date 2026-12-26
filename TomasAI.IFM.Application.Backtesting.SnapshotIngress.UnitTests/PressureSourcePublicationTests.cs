using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
public sealed class PressureSourcePublicationTests
{
 const long Second=1_000_000_000;
 static EsDailyFactOnlyNativePublication Source(EsDailyPressureWindowFacts? pressure)=>new(new(Guid.Parse("e561eaad-f6dd-42a9-98b7-4a765d4b953e"),new(1,pressure?.SignalNs??1831*Second,6000,1,new()){OriginalSourceOrdinal=912},null,null,null,null,1831*Second+100),"ES20261218",new(2026,11,4),new string('a',64),null,null,"FactOnly.v1",new string('b',64),true,PressureFacts:pressure);
 static EsDailyPressureWindowFacts Dense(){EsDailyPriceVolumeState? s=null;for(var i=1;i<=1831;i++)s=EsDailyPriceVolume.Append(s,i*Second,6000+i*.25,10);return EsDailyPriceVolume.Measure(s!,1831*Second);}
 [Fact]public void QualifiedExactOrdinalFactsPreserveNativeDirectionAndOriginalReceipt(){var source=Source(Dense());var up=EsDailySnapshotPressurePublication.Create(source,1).Value!;var down=EsDailySnapshotPressurePublication.Create(source,-1).Value!;Assert.Equal("Qualified",up.Qualification.Value);Assert.Equal(BitConverter.DoubleToUInt64Bits(1d).ToString("x16"),up.Efficiency.Value!.BitsHex);Assert.Equal(BitConverter.DoubleToUInt64Bits(-1d).ToString("x16"),down.Efficiency.Value!.BitsHex);Assert.Equal("912",up.Receipt.Value!.SourceOrdinal.Value!.ExactText);Assert.Equal(source.OriginalInputSha256,up.Receipt.Value.PayloadSha256.Value);Assert.Equal((1831*Second).ToString(),up.MaximumSourceNs.Value!.ExactText);}
 [Fact]public void MissingSourceOrDirectionCannotBecomeDeclaredPressureFallback(){Assert.Null(EsDailySnapshotPressurePublication.Create(Source(null),1).Value);var noDirection=EsDailySnapshotPressurePublication.Create(Source(Dense()),null).Value!;Assert.Null(noDirection.Qualification.Value);Assert.Null(noDirection.Efficiency.Value);Assert.Null(noDirection.FallbackReason.Value);Assert.NotNull(noDirection.RecentVolume.Value);}
 [Fact]public void ActualUnqualifiedOriginalVolumeUsesExactLegacyFallbackReason(){var facts=EsDailyPriceVolume.Measure(EsDailyPriceVolume.Append(null,Second,6000,10),Second);var p=EsDailySnapshotPressurePublication.Create(Source(facts),1).Value!;Assert.Equal("Unqualified",p.Qualification.Value);Assert.Equal("UnqualifiedPV",p.FallbackReason.Value);Assert.Null(p.Activity.Value);Assert.Equal("0000000000000000",p.BaselineUsableSeconds.Value!.BitsHex);}
}
