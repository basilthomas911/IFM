using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Coordinate-contract fixtures only; they issue no journal ACK or financial effect.</summary>
public sealed class EsDailyTypedNativeOriginTests
{
    static (Guid Run, EsDailySnapshotCaptureTrigger Trigger, EsDailyTypedPreparedSourceCoordinate Raw,
        EsDailyTypedNativeOrigin Origin, EsDailyFactOnlyNativePublication Publication) Fixture()
    {
        var run = Guid.NewGuid(); var resident = Guid.NewGuid(); var native = Guid.NewGuid();
        var session = new EsDailySessionEntityId(run, new(2026, 11, 4), "ES20261218", "Unit.Contract");
        var raw = new EsDailyTypedPreparedSourceCoordinate(resident, 5, 5, 1000, 1001, 1002, 6000m, new('a', 64), new('b', 64));
        var trigger = new EsDailySnapshotCaptureTrigger("Unit", run.ToString("D"), Guid.NewGuid(), resident.ToString("D"), 5, 1000, 1100);
        var committed = new EsDailyCommittedExitFrame(session, Guid.NewGuid(),
            new(1, 1000, 6000m, 1, false, 1, false, -1) { OriginalNativeEpoch = native, OriginalNativeOrdinal = 3, OriginalNativeObservationId = Guid.NewGuid() },
            Guid.NewGuid(), 2);
        var origin = new EsDailyTypedNativeOrigin(EsDailyFieldStatus.Present, run, resident, 5, 5, 1002,
            Guid.NewGuid(), native, 3, Guid.NewGuid(), new('c', 64), committed);
        var wave = new EsDailyWaveCheckpoint { Direction = 1, DcOrdinal = 2, DcNs = 900, DcPrice = 5990m,
            Threshold = 10, RthDc = true, SourceFactsCompleteSinceDc = true,
            DcSourceTuple = new(2, 900, 5990m), First15Crossing = new(3, 1000, 6000m) };
        var facts = new EsDailyRetainedSourceFacts(native, new(3, 1000, 6000m, 1, new()) { OriginalSourceOrdinal = 3 }, wave, null, null, null, 1002);
        var publication = new EsDailyFactOnlyNativePublication(facts, session.Contract, session.Date, new('b', 64),
            null, null, "Unit.DataContract", new('a', 64), true);
        return (run, trigger, raw, origin, publication);
    }

    [Fact]
    public void Genuine_native_view_keeps_wave_coordinates_consistent_when_raw_book_rows_intervene()
    {
        var f = Fixture(); var bound = EsDailyTypedNativeOriginBinding.Bind(f.Run, f.Trigger, f.Raw, f.Origin, f.Publication);
        Assert.Null(bound.FinancialBlockReason);
        Assert.Equal(3, bound.Trigger.SourceOrdinal); Assert.Equal(5, f.Raw.OriginalRawOrdinal);
        Assert.Same(f.Publication, bound.NativePublication);
        var view = EsDailyRetainedFactsSnapshotAdapter.TryCreateRuntimeFacts(bound.NativePublication!.Facts, bound.Trigger)!;
        var wave = view.Targets[EsDailyStrategyCode.MorningBull].MorningBull.Value!.Wave.Value!;
        Assert.Equal("2", wave.Dc.Value!.SourceOrdinal.Value!.ExactText);
        Assert.Equal("3", wave.First15Crossing.Value!.SourceOrdinal.Value!.ExactText);
        Assert.Equal(3, view.SourceOrdinal);
    }

    [Theory]
    [InlineData("raw-coordinate-view")]
    [InlineData("price")]
    [InlineData("missing")]
    public void Missing_or_conflicting_association_blocks_finance_without_relabelling_raw_facts(string fault)
    {
        var f = Fixture(); var origin = f.Origin; var publication = f.Publication;
        if (fault == "raw-coordinate-view") publication = publication with { Facts = publication.Facts with { Frame = publication.Facts.Frame with { OriginalSourceOrdinal = 5 } } };
        if (fault == "price") origin = origin with { Committed = origin.Committed! with { Frame = origin.Committed.Frame with { Price = 5999m } } };
        if (fault == "missing") origin = origin with { Status = EsDailyFieldStatus.NotCaptured, Reason = "No committed original association.", NativeOrdinal = null, Committed = null };
        var bound = EsDailyTypedNativeOriginBinding.Bind(f.Run, f.Trigger, f.Raw, origin, publication);
        Assert.NotNull(bound.FinancialBlockReason); Assert.Null(bound.NativePublication);
        Assert.Equal(f.Trigger, bound.Trigger);
        var session = new EsDailyTypedWorkflowSession(() => 1);
        var evaluated = session.Evaluate(bound.Trigger, new(null, []) { PreparedSource = f.Raw, NativeOrigin = origin, FinancialBlockReason = bound.FinancialBlockReason });
        Assert.Equal(4, evaluated.Runtime.SnapshotCount); Assert.Equal(20, evaluated.Runtime.DecisionCount);
    }

    [Fact]
    public void Raw_and_native_provenance_are_distinct_and_only_materialized_at_cold_boundary()
    {
        var f = Fixture(); var descriptor = new EsDailyTypedPreparedOriginAudit(f.Raw, f.Origin, null);
        var map = Assert.IsType<EsDailyCanonicalValue.Map>(descriptor.MaterializeValue());
        Assert.Equal("5", Assert.IsType<EsDailyCanonicalValue.Integer>(map.Entries.Single(p => p.Key == "originalRawOrdinal").Value).Value);
        Assert.Equal("3", Assert.IsType<EsDailyCanonicalValue.Integer>(map.Entries.Single(p => p.Key == "nativeOrdinal").Value).Value);
        using (EsDailyRuntimeHotPathScope.Enter()) Assert.Throws<InvalidOperationException>(() => descriptor.MaterializeValue());
    }

    [Fact]
    public void Persisted_and_later_query_materialization_use_the_same_captured_origin_and_snapshot_hash()
    {
        var f = Fixture(); var session = new EsDailyTypedWorkflowSession(() => 1);
        var evaluated = session.Evaluate(f.Trigger, new(null, []) { PreparedSource = f.Raw, NativeOrigin = f.Origin });
        Assert.IsType<EsDailyTypedPreparedOriginAudit>(evaluated.Runtime.Group.PreparedSourceAudit);
        var limits = new EsDailyCanonicalLimits(128, 1048576, 100000);
        var persisted = EsDailyRuntimeWireMaterializer.Materialize(evaluated.Runtime, limits, new EsDailyRuntimePayloadMaterializer());
        var queried = EsDailyRuntimeWireMaterializer.Materialize(evaluated.Runtime, limits, new EsDailyRuntimePayloadMaterializer());
        Assert.Equal(persisted.Snapshots.Select(s => s.SnapshotHash), queried.Snapshots.Select(s => s.SnapshotHash));
        Assert.All(queried.Snapshots, s => Assert.Contains("ES.Daily.PreparedNativeSourceBinding.v1", s.Extensions.Keys));
        Assert.All(evaluated.Runtime.Group.Snapshots, s => Assert.Null(s.Facts.SnapshotHash));
    }
}
