using System.Text.Json;
using Ifm.ResearchCohortInputs;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
public sealed class CohortTests
{
 static CohortObservation[] Data(){var p=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../.artifacts/sp15/nov3-causal-cohort-inputs-v1/cohort-checkpoints.json"));return JsonSerializer.Deserialize<CohortObservation[]>(File.ReadAllBytes(p),EsDailySnapshotJson.CreateOptions())!;}
 [Fact]public void AllElevenOriginalCausalCheckpointsRetainActualWarmCountsAndNoGeneratedIds(){var rows=Data();Assert.Equal(11,rows.Length);Assert.Equal(11,rows.Select(o=>o.OriginalRawOrdinal).Distinct().Count());foreach(var row in rows)CohortRecordValidation.Require(row);}
 [Theory][InlineData("ordinal")][InlineData("warmCount")][InlineData("atrCount")][InlineData("emaBits")][InlineData("atrBits")][InlineData("availableTime")][InlineData("inventedEventId")][InlineData("inventedLog")][InlineData("model")]
 public void ChangedCheckpointSourceBitsTimingOrGeneratedIdentityCannotBeUsed(string change){var r=Data()[0];r=change switch{"ordinal"=>r with{OriginalRawOrdinal=0},"warmCount"=>r with{ActualEmaCheckpoint=r.ActualEmaCheckpoint with{Count=199}},"atrCount"=>r with{ActualAtrCheckpoint=r.ActualAtrCheckpoint with{ObservationCount=13}},"emaBits"=>r with{Numeric=r.Numeric with{Ema20=Math.BitIncrement(r.Numeric.Ema20)}},"atrBits"=>r with{Numeric=r.Numeric with{Atr14=Math.BitIncrement(r.Numeric.Atr14)}},"availableTime"=>r with{ModeledAvailableNs=r.OriginalEventNs+1},"inventedEventId"=>r with{Numeric=r.Numeric with{EmaEventId=Guid.NewGuid()}},"inventedLog"=>r with{Numeric=r.Numeric with{AtrEventLogId=1}},_=>r with{AvailabilityModel="ObservedNativePublication"}};Assert.Throws<InvalidDataException>(()=>CohortRecordValidation.Require(r));}
}
