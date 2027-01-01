using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using System.Collections.Immutable;
using NSubstitute;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Capture;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;

namespace TomasAI.IFM.Application.Backtesting.RunHost.UnitTests;

/// <summary>Real typed evaluator and adapter with isolated synthetic policy inputs. The material callback
/// records no order, fill, broker account, database or fee. These are component state tests only.</summary>
public sealed class EsDailyV29WaveFinancialInputTests
{
    static string Describe(EsDailyRuntimeGroupResult result) => string.Join("\n", result.Decisions.Select(d => $"{d.Snapshot.Strategy}/{d.Operator}: {d.BusinessDecision} {d.ReasonCode} {d.Explanation}")) + "\n" +
        string.Join("\n", result.Decisions.Select(d => d.Payload).OfType<EsDailyRuntimeSelectionPayload>().Take(1)
            .SelectMany(p => p.Evidence.Assessments).Select(a => $"Participation {a.Snapshot.Strategy}: {a.ReasonCode} {a.Explanation}"));
    static EsDailyWaveFinancialInput View(EsDailyWavePositionState state = EsDailyWavePositionState.Flat,
        long revision = 1) => new()
    {
        PositionState = state, AdmissionState = EsDailyStrategyAdmissionState.Normal,
        FinancialRevision = revision, AdmissionRevision = revision, ObservedNs = SnapshotAdapterFixture.At,
        Account = "Paper.Synthetic", PortfolioId = 100, FundId = 200, Contract = "ES20261218",
        SignedQuantity = state == EsDailyWavePositionState.Open ? 1m : 0m, LastOutcome = "SyntheticConfirmed"
    };

    internal sealed class Fixture
    {
        static EsDailyStrategySnapshot[] DeclaredInputs()
        {
            var facts = SnapshotSemanticFixture.Inputs();
            // This older controlled fixture predates explicit H2 qualification/count fields. Its
            // five declared expected sessions are all present and complete; preserve those facts
            // and their original severity/PV values rather than choosing an unqualified fallback.
            var i = Array.FindIndex(facts, f => f.Identity.StrategyCode == EsDailyStrategyCode.MorningBull);
            var bull = facts[i].MorningBull.Value!; var history = bull.History.Value!;
            var expected = history.ExpectedSessions.Value!.Items;
            var actual = history.EligibleSessions.Value!.Items;
            var complete = expected.Length == 5 && expected.All(e => actual.Any(a =>
                a.SessionId.Value == e.SessionId.Value && a.Complete.Value?.Value == true && a.Eligible.Value?.Value == true));
            Assert.True(complete, "Controlled fixture must supply all five complete H2 sessions.");
            facts[i] = facts[i] with { SnapshotHash = null, MorningBull = facts[i].MorningBull with
            {
                Value = bull with { History = bull.History with { Value = history with
                {
                    Qualified = EsDailyField<EsDailyFlag>.Present(new(complete)),
                    PriorSessions = EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64, "sessions",
                        "SyntheticControlled.V29HistoryFieldMigration", ExactText: actual.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                } } }
            } };
            return facts;
        }
        public readonly EsDailyStrategySnapshot[] Facts = DeclaredInputs();
        public readonly EsDailyTypedWorkflowSession Session = new(() => SnapshotAdapterFixture.At);
        public EsDailyWaveFinancialInput Current = View();
        public EsDailyRuntimeGroupResult? Audited;
        public int Reads;
        public readonly EsDailyTypedFinancialAdapter Adapter;
        public readonly EsDailySnapshotCaptureTrigger FirstTrigger;
        public Fixture(EsDailyTypedAsyncHandoff? owner = null, bool combinedCapture = false)
        {
            var first = Facts[0]; var cut = first.ObservationCut.Value!;
            long Number(EsDailyField<EsDailyNumber> number) => long.Parse(number.Value!.ExactText!);
            var commonInstrument = first.InstrumentSession with { Value = first.InstrumentSession.Value! with
            {
                Windows = EsDailyField<EsDailyWindowRoster>.Present(new() { Items = Facts.SelectMany(s =>
                    s.InstrumentSession.Value!.Windows.Value!.Items).ToImmutableArray() })
            } };
            FirstTrigger = new(first.Identity.Namespace, first.Identity.EvaluationScopeId,
                Guid.NewGuid(), cut.SourceEpoch.Value, Number(cut.SourceOrdinal), Number(cut.ExchangeEventNs),
                SnapshotAdapterFixture.At, SnapshotAdapterFixture.At, SnapshotAdapterFixture.At,
                InstrumentFacts: commonInstrument, SignalCreatedNs: SnapshotAdapterFixture.At, OriginalCreatedOnNs: SnapshotAdapterFixture.At, ClockDomain: "SnapshotSourceDomain");
            var authority = new EsDailySnapshotAuxiliaryPublication(FirstTrigger.Namespace, FirstTrigger.EvaluationScopeId,
                first.InstrumentSession.Value!.Contract.Value!, first.InstrumentSession.Value.ValueDate.Value!,
                "SyntheticControlled.V29Authority", SnapshotAdapterFixture.At, 1,
                Facts.ToImmutableDictionary(s => s.Identity.StrategyCode, s => new EsDailySnapshotAuxiliaryTarget
                {
                    Extensions = ImmutableDictionary<string, EsDailyCanonicalValue>.Empty.Add(
                        EsDailyCapturedRiskAuthorityCodec.ExtensionKey, s.Extensions[EsDailyCapturedRiskAuthorityCodec.ExtensionKey])
                }));
            var binding = new EsDailyTypedFinancialBinding(
                (_, _) => throw new InvalidOperationException("SQL authority read is forbidden in this test."),
                Substitute.For<IEsDailySnapshotDecisionSink>(),
                _ => throw new InvalidOperationException("Audit drain is forbidden during evaluation."),
                Substitute.For<IEsDailySnapshotPostDecisionHandoff>(), _ => ValueTask.CompletedTask, CancellationToken.None,
                observeRuntime: runtime => { Audited = runtime; return true; }, asyncHandoff: owner,
                readCachedAuthority: _ => combinedCapture ? throw new InvalidOperationException("Split authority reader must not run.") : authority,
                readCachedPositionState: _ => combinedCapture ? throw new InvalidOperationException("Split position reader must not run.") : ReadPosition(),
                readCachedFinancialInput: combinedCapture ? _ => new EsDailyTypedFinancialCapture(authority, ReadPosition()) : null);
            Adapter = new(Session, SnapshotAdapterFixture.Limits, binding);
        }
        EsDailyWaveFinancialInput ReadPosition() { Reads++; return Current; }
        public ValueTask<EsDailyTypedApplicationResult> Evaluate() => Adapter.EvaluateAsync(
            FirstTrigger with { OriginalTriggerId = Guid.NewGuid() },
            new(new(FirstTrigger.SourceEpoch!, FirstTrigger.SourceOrdinal!.Value, SnapshotAdapterFixture.At,
                Facts.ToImmutableDictionary(s => s.Identity.StrategyCode)), []));
    }

    [Fact]
    public async Task Flat_input_is_preserved_when_actual_adapter_accepts_Pending_and_audit_observes_same_outcome()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var owner = new EsDailyTypedAsyncHandoff(async (_, _) =>
        {
            Interlocked.Increment(ref calls); entered.TrySetResult(); await release.Task;
        }, () => null, CancellationToken.None);
        var f = new Fixture(owner); var captured = f.Current;
        try
        {
            var pending = f.Evaluate();
            Assert.True(pending.IsCompletedSuccessfully);
            var first = await pending;
            Assert.True(first.Evaluation.Runtime.Decisions.Any(d => d.Operator == EsDailyOperator.RiskManagement &&
                d.BusinessDecision == EsDailyBusinessDecision.RiskApproved), Describe(first.Evaluation.Runtime));
            Assert.Equal("Pending", first.FinancialHandoff?.Phase);
            Assert.Same(first.Evaluation.Runtime, f.Audited);
            Assert.Equal("Pending", f.Audited!.FinancialHandoff?.Phase);
            Assert.Equal(1, f.Reads);
            Assert.Equal(20, first.Evaluation.Runtime.DecisionCount);
            Assert.All(first.Evaluation.Runtime.Group.Snapshots, s =>
            {
                Assert.Same(captured, s.Facts.WaveFinancialInput);
                Assert.Equal(EsDailyWavePositionState.Flat, s.Facts.WaveFinancialInput!.PositionState);
                Assert.Null(s.Facts.SnapshotHash);
            });
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            f.Current = View(EsDailyWavePositionState.OpeningPending, 2);
            var second = await f.Evaluate();
            Assert.All(second.Evaluation.Runtime.Group.Snapshots,
                s => Assert.Same(f.Current, s.Facts.WaveFinancialInput));
            Assert.Equal(1, calls);
            Assert.Equal("TradeSubmissionPending", owner.TrySubmit(second.Evaluation.Runtime, CancellationToken.None).Reason);
            Assert.All(first.Evaluation.Runtime.Group.Snapshots,
                s => Assert.Equal(EsDailyWavePositionState.Flat, s.Facts.WaveFinancialInput!.PositionState));
        }
        finally { release.TrySetResult(); await owner.JoinAdmissionAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task Combined_cached_capture_never_falls_back_to_split_or_SQL_readers()
    {
        var f = new Fixture(combinedCapture: true); var captured = f.Current;
        var result = await f.Evaluate();
        Assert.Equal(1, f.Reads);
        Assert.Null(result.FinancialInputFailure);
        Assert.True(result.Evaluation.Runtime.Decisions.Any(d => d.Operator == EsDailyOperator.RiskManagement &&
            d.BusinessDecision == EsDailyBusinessDecision.RiskApproved), Describe(result.Evaluation.Runtime));
        Assert.All(result.Evaluation.Runtime.Group.Snapshots, s => Assert.Same(captured, s.Facts.WaveFinancialInput));
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
    }

    [Theory]
    [InlineData(EsDailyWavePositionState.Open, "OpeningFill")]
    [InlineData(EsDailyWavePositionState.Open, "FeeReconciled")]
    [InlineData(EsDailyWavePositionState.Flat, "CloseReconciled")]
    public async Task Financial_publication_can_advance_without_a_wave_and_next_capture_uses_new_version(
        EsDailyWavePositionState state, string outcome)
    {
        var f = new Fixture(); var original = f.Current;
        var first = await f.Evaluate();
        Assert.Equal(1, f.Session.EvaluationCount);
        // An external financial owner would publish this typed immutable value. No broker effect occurs here.
        f.Current = View(state, 2) with { LastOutcome = outcome };
        Assert.Equal(1, f.Session.EvaluationCount);
        Assert.All(first.Evaluation.Runtime.Group.Snapshots, s => Assert.Same(original, s.Facts.WaveFinancialInput));
        var second = await f.Evaluate();
        Assert.All(second.Evaluation.Runtime.Group.Snapshots, s =>
        {
            Assert.Same(f.Current, s.Facts.WaveFinancialInput);
            Assert.Equal(2, s.Facts.WaveFinancialInput!.FinancialRevision);
            Assert.Equal(outcome, s.Facts.WaveFinancialInput.LastOutcome);
        });
        Assert.Equal(1, original.FinancialRevision);
        Assert.Equal(2, f.Reads);
    }

    [Theory]
    [InlineData(EsDailyStrategyAdmissionState.RecoveryPending)]
    [InlineData(EsDailyStrategyAdmissionState.Recovering)]
    public async Task Recovery_gate_keeps_five_decisions_per_target_but_starts_no_material_work(
        EsDailyStrategyAdmissionState gate)
    {
        var calls = 0;
        var owner = new EsDailyTypedAsyncHandoff((_, _) => { calls++; return ValueTask.CompletedTask; },
            () => null, CancellationToken.None);
        var f = new Fixture(owner);
        f.Current = View(EsDailyWavePositionState.Open) with { AdmissionState = gate, Reason = "Recovery clearance unavailable" };
        var result = await f.Evaluate();
        Assert.Equal(4, result.Evaluation.Runtime.SnapshotCount);
        Assert.Equal(20, result.Evaluation.Runtime.DecisionCount);
        Assert.All(result.Evaluation.Runtime.Group.Snapshots, s =>
        {
            Assert.Equal(EsDailyWavePositionState.Open, s.Facts.WaveFinancialInput!.PositionState);
            Assert.Equal(gate, s.Facts.WaveFinancialInput.AdmissionState);
        });
        Assert.Null(result.FinancialInputFailure);
        Assert.Equal("Rejected", result.FinancialHandoff?.Phase);
        Assert.StartsWith(gate.ToString(), result.FinancialHandoff?.Reason);
        Assert.Equal(0, calls);
        Assert.False(owner.IsPending);
    }
}
