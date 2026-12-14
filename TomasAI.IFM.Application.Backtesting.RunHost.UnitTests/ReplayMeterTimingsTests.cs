using System.Diagnostics.Metrics;
using TomasAI.IFM.Application.Backtesting.Replay;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

[CollectionDefinition("Replay owner meter observations", DisableParallelization = true)]
public sealed class ReplayOwnerMeterCollection;

[Collection("Replay owner meter observations")]
public sealed class ReplayMeterTimingsTests
{
    [Fact]
    public async Task Optional_artifact_failure_is_explicit_and_leaves_the_listener_closed()
    {
        var path = Path.Combine(Path.GetTempPath(), "ifm-meter-evidence-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(path, "Controlled file prevents creating the artifact directory");
        try
        {
            using var source = new Meter("TomasAI.IFM.Shared.EventModelActor");
            var duration = source.CreateHistogram<double>("ifm.actor.stage.duration", "ms");
            using var observation = new ReplayMeterTimings();
            duration.Record(3);
            var scope = new ReplayStageTimingScope(Guid.NewGuid(), 1, new('a', 64), new('b', 64), new('c', 64), new('d', 64));
            var evidence = await ReplayMeterTimingEvidenceWriter.CaptureAsync(observation, path, scope, CancellationToken.None);
            Assert.Equal("Unavailable", evidence.Availability); Assert.NotNull(evidence.ErrorType);
            Assert.Null(evidence.Path); Assert.Null(evidence.Sha256);
            var stopped = observation.StopAndSnapshot(); duration.Record(100);
            Assert.Equal(stopped, observation.StopAndSnapshot());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Collects_existing_owner_stages_and_batch_units_without_identity_tags_or_late_measurements()
    {
        using var actor = new Meter("TomasAI.IFM.Shared.EventModelActor");
        var stage = actor.CreateHistogram<double>("ifm.actor.stage.duration", "ms");
        using var audit = new Meter("TomasAI.IFM.CommandAuditPersistence");
        var batch = audit.CreateHistogram<long>("ifm.command_audit.batch.commands", "commands");
        audit.CreateObservableCounter<long>("ifm.command_audit.listener.failures", () => 7L, "failures");
        using var observed = new ReplayMeterTimings();
        stage.Record(2.5, new("stage", "persistence"), new("actor.type", "Command"), new("message_id", "PRIVATE-IDENTITY"));
        stage.Record(7.5, new("actor.type", "Command"), new("stage", "persistence"));
        batch.Record(4, new KeyValuePair<string, object?>("batch_mode", "ImmediateDrain"));
        var snapshot = observed.StopAndSnapshot();
        Assert.True(snapshot.PhysicalDiagnosticsOnly);
        Assert.Equal(0, snapshot.DroppedMeasurements);
        var timing = Assert.Single(snapshot.Measurements, row => row.Instrument == stage.Name);
        Assert.Equal("ms", timing.Unit); Assert.Equal(2, timing.Count); Assert.Equal(10, timing.Total); Assert.Equal(7.5, timing.Maximum);
        Assert.Equal("actor.type=Command;stage=persistence", timing.Tags);
        var size = Assert.Single(snapshot.Measurements, row => row.Instrument == batch.Name);
        Assert.Equal("commands", size.Unit); Assert.Equal(4, size.Total);
        Assert.True(Assert.Single(snapshot.Measurements, row => row.Instrument == "ifm.command_audit.listener.failures"
            && row.Unit == "failures").Total >= 7);
        stage.Record(100);
        Assert.Equal(snapshot, observed.StopAndSnapshot());
    }

    [Fact]
    public void Foreign_meters_invalid_values_and_excess_cardinality_cannot_grow_or_fault_observation()
    {
        using var foreign = new Meter("DifferentPublisher");
        var ignored = foreign.CreateHistogram<double>("ifm.actor.stage.duration", "ms");
        using var meter = new Meter("TomasAI.IFM.Application.EventProjector");
        var stage = meter.CreateHistogram<double>("ifm.event_projector.stage.duration", "ms");
        using var observed = new ReplayMeterTimings();
        ignored.Record(1);
        stage.Record(double.NaN); stage.Record(-1);
        stage.Record(1, new KeyValuePair<string, object?>("projector", new string('x', 257)));
        for (var i = 0; i < ReplayMeterTimings.MaximumSeries + 10; i++)
            stage.Record(1, new KeyValuePair<string, object?>("projector", "controlled" + i));
        var snapshot = observed.StopAndSnapshot();
        Assert.Equal(ReplayMeterTimings.MaximumSeries, snapshot.Measurements.Length);
        Assert.True(snapshot.DroppedMeasurements >= 13); // Other real lifetime failure counters may also meet the full bound.
        Assert.All(snapshot.Measurements, row => Assert.Equal(stage.Name, row.Instrument));
    }
}
