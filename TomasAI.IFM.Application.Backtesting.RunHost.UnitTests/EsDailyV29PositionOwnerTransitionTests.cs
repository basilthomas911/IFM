using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Pure RAM publication/admission transitions only. Observed outcomes below are declared
/// synthetic callback values, not broker, cancellation, accounting or financial lifecycle evidence.</summary>
public sealed class EsDailyV29PositionOwnerTransitionTests
{
    static EsDailyWaveFinancialInput Flat(long revision = 1) => new()
    {
        Account = "V29.PureOwner", PortfolioId = 100, FundId = 200, Contract = "ES20261218",
        PositionState = EsDailyWavePositionState.Flat, AdmissionState = EsDailyStrategyAdmissionState.Normal,
        FinancialRevision = revision, ObservedNs = 100 + revision, SignedQuantity = 0, LastOutcome = "SyntheticFlat"
    };
    static EsDailyWavePositionOwner Fresh()
    {
        var owner = new EsDailyWavePositionOwner(); owner.InitializeFreshNormal(Flat()); return owner;
    }
    static bool Publish(EsDailyWavePositionOwner owner, EsDailyWavePositionState state, decimal quantity, string outcome)
    {
        var before = owner.Read();
        return owner.TryPublishObserved(before with { PositionState = state, SignedQuantity = quantity,
            FinancialRevision = before.FinancialRevision + 1, ObservedNs = before.ObservedNs + 1, LastOutcome = outcome },
            before.AdmissionRevision);
    }

    [Fact]
    public void Old_Flat_refresh_cannot_erase_an_accepted_pending_wave()
    {
        var owner = Fresh(); var old = owner.Read();
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 200));
        var pending = owner.Read();
        Assert.Equal(EsDailyWavePositionState.Flat, old.PositionState);
        Assert.Equal(EsDailyWavePositionState.OpeningPending, pending.PositionState);
        Assert.False(owner.TryPublishObserved(Flat(2), old.AdmissionRevision));
        Assert.Same(pending, owner.Read());
        Assert.False(owner.TryReserveOpening(Guid.NewGuid(), 201));
    }

    [Fact]
    public async Task Dispatch_completion_cannot_clear_the_position_owners_pending_admission()
    {
        var owner = Fresh();
        var handoff = new EsDailyTypedAsyncHandoff((_, _) => ValueTask.CompletedTask,
            () => owner.OpeningBlockReason, CancellationToken.None, group => owner.TryReserveOpening(group, 200));
        var session = new EsDailyTypedWorkflowSession(() => 1);
        var group = session.Evaluate(new("V29", Guid.NewGuid().ToString("D"), Guid.NewGuid(), "epoch", 1, 1, 1), new(null, [])).Runtime;
        Assert.Equal("Pending", handoff.TrySubmit(group, CancellationToken.None).Phase);
        await handoff.JoinAdmissionAsync(CancellationToken.None);
        Assert.False(handoff.IsPending); // Local worker has joined; financial pending publication remains.
        Assert.Equal(EsDailyWavePositionState.OpeningPending, owner.Read().PositionState);
        Assert.Equal("TradeSubmissionPending", handoff.TrySubmit(group, CancellationToken.None).Reason);
    }

    [Theory]
    [InlineData("DefinitiveNonDispatch")]
    [InlineData("ReconciledUnfilledCancellation")]
    public void Normal_confirmed_unused_reservation_release_permits_a_later_eligible_wave(string outcome)
    {
        var owner = Fresh();
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 200));
        Assert.True(Publish(owner, EsDailyWavePositionState.Flat, 0, outcome));
        Assert.Null(owner.OpeningBlockReason);
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 201));
    }

    [Fact]
    public void Fill_close_ack_adjustment_and_confirmed_closure_keep_distinct_admission_states()
    {
        var owner = Fresh();
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 200));
        Assert.True(Publish(owner, EsDailyWavePositionState.Open, 1, "OpeningFill"));
        var opened = owner.Read();
        Assert.Equal("PositionAlreadyOpen", owner.OpeningBlockReason);
        Assert.False(owner.TryReserveOpening(Guid.NewGuid(), 201));
        Assert.True(Publish(owner, EsDailyWavePositionState.ClosingAdjustmentPending, 1, "CloseAcknowledged"));
        Assert.Equal("ClosingOrAdjustmentPending", owner.OpeningBlockReason);
        Assert.False(owner.TryReserveOpening(Guid.NewGuid(), 202));
        Assert.True(Publish(owner, EsDailyWavePositionState.Open, 1, "AdjustmentResolvedStillOpen"));
        Assert.Equal("PositionAlreadyOpen", owner.OpeningBlockReason);
        Assert.True(Publish(owner, EsDailyWavePositionState.Flat, 0, "CloseFinanciallyReconciled"));
        Assert.Null(owner.OpeningBlockReason);
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 203));
        Assert.Equal(EsDailyWavePositionState.Open, opened.PositionState);
        Assert.Equal(1, opened.SignedQuantity);
    }

    [Fact]
    public void Unused_handoff_release_is_bound_to_its_actual_group()
    {
        var owner = Fresh(); var group = Guid.NewGuid();
        Assert.True(owner.TryReserveOpening(group, 200));
        var pending = owner.Read();
        Assert.Equal(group, pending.HandoffGroupId);
        Assert.False(owner.TryReleaseUnusedHandoff(Guid.NewGuid(), 201));
        Assert.Same(pending, owner.Read());
        Assert.True(owner.TryReleaseUnusedHandoff(group, 201));
        Assert.Null(owner.Read().HandoffGroupId);
        Assert.Null(owner.OpeningBlockReason);
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 202));
    }

    [Fact]
    public void Unused_handoff_release_cannot_discharge_a_prepared_financial_operation()
    {
        var owner = Fresh(); var group = Guid.NewGuid();
        Assert.True(owner.TryReserveOpening(group, 200));
        var pending = owner.Read(); var operation = Guid.NewGuid();
        Assert.True(owner.TryPublishObserved(pending with { OpeningOperationId = operation,
            ObservedNs = 201, LastOutcome = "Prepared" }, pending.AdmissionRevision));
        Assert.False(owner.TryReleaseUnusedHandoff(group, 202));
        Assert.Equal(operation, owner.Read().OpeningOperationId);
        Assert.Equal("TradeSubmissionPending", owner.OpeningBlockReason);
    }

    [Fact]
    public void Unknown_outcome_keeps_entry_blocked_after_async_worker_has_returned()
    {
        var owner = Fresh();
        Assert.True(owner.TryReserveOpening(Guid.NewGuid(), 200));
        Assert.True(Publish(owner, EsDailyWavePositionState.UnavailableUnresolved, 0, "OutcomeUnknown"));
        Assert.Equal("FinancialStateUnavailable", owner.OpeningBlockReason);
        Assert.False(owner.TryReserveOpening(Guid.NewGuid(), 201));
    }

    [Fact]
    public void Missing_financial_revision_cannot_replace_an_already_observed_version()
    {
        var owner = Fresh(); var prior = owner.Read();
        Assert.Throws<InvalidDataException>(() => owner.TryPublishObserved(prior with
        {
            FinancialRevision = null, ObservedNs = prior.ObservedNs + 1
        }, prior.AdmissionRevision));
        Assert.Same(prior, owner.Read());
    }

    [Fact]
    public void Recovery_gate_does_not_prevent_financial_updates_or_offer_a_clearance_shortcut()
    {
        var owner = Fresh();
        Assert.True(Publish(owner, EsDailyWavePositionState.Open, 1, "OpeningFill"));
        owner.MarkRecoveryPending("ClearanceDeferred", 200);
        Assert.Equal("RecoveryPending", owner.OpeningBlockReason);
        var pending = owner.Read();
        Assert.True(Publish(owner, EsDailyWavePositionState.ClosingAdjustmentPending, 1, "CloseAcknowledged"));
        Assert.True(Publish(owner, EsDailyWavePositionState.Flat, 0, "CloseFinanciallyReconciled"));
        Assert.Equal(EsDailyStrategyAdmissionState.RecoveryPending, owner.Read().AdmissionState);
        Assert.Equal("RecoveryPending", owner.OpeningBlockReason);
        Assert.False(owner.TryReserveOpening(Guid.NewGuid(), 201));
        Assert.Throws<InvalidOperationException>(() => owner.InitializeFreshNormal(Flat(5)));
        Assert.Equal(EsDailyWavePositionState.Open, pending.PositionState);
        Assert.Equal(1, pending.SignedQuantity);
    }
}
