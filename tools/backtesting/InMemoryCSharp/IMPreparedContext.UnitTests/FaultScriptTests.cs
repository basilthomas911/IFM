using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Ifm.InMemoryCSharp;
public sealed class FaultScriptTests
{
    static readonly FaultBoundary BeforeMarket=new(FaultBoundaryPoint.Operator,FaultBoundaryTiming.Before,11,FaultOperator.MarketCondition,FaultTarget.MorningBull);
    static FaultInstruction Missing(int occurrence=1)=>new("missing.atr",new(BeforeMarket.Point,BeforeMarket.Timing,BeforeMarket.Ordinal,occurrence,BeforeMarket.Operator,BeforeMarket.Target),FaultAction.MissingInput,FaultObservedOutcome.InputUnavailable,MissingInputField.Atr14);
    static FaultScript Script(params FaultInstruction[] faults)=>new(FaultScript.Version,faults.ToImmutableArray());
    [Fact]public void Portable_script_roundtrip_and_strict_unknown_property_rejection()
    {
        var original=Script(Missing());var bytes=JsonSerializer.SerializeToUtf8Bytes(original,FaultScript.JsonOptions());var parsed=FaultScript.Parse(bytes);Assert.Equal(original.Faults[0],parsed.Faults[0]);
        Assert.Throws<JsonException>(()=>FaultScript.Parse(Encoding.UTF8.GetBytes("{\"schema\":\"IFM.InMemoryFaultScript.v1\",\"faults\":[],\"plugin\":\"x\"}")));
        Assert.Throws<InvalidDataException>(()=>FaultScript.Parse(new byte[65537]));
    }
    [Fact]public void Invalid_scripts_cannot_scope_posthandoff_rejection_or_unnamed_operator()
    {
        var missing=Missing();
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(missing with{Selector=missing.Selector with{Operator=FaultOperator.None}})));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(missing with{Selector=missing.Selector with{Occurrence=0}})));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(missing,missing)));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(new FaultInstruction("reject",new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.After,11),FaultAction.KnownPrehandoffRejection,FaultObservedOutcome.Rejected))));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(missing with{ExpectedOutcome=FaultObservedOutcome.Succeeded})));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(missing with{Selector=missing.Selector with{Timing=FaultBoundaryTiming.After}})));
    }
    [Fact]public void Occurrence_fires_once_and_after_operator_has_independent_identity()
    {
        var d=new FaultScriptDispatcher(Script(Missing(2)));Assert.Null(d.Hit(BeforeMarket with{Timing=FaultBoundaryTiming.After}));
        Assert.Null(d.Hit(BeforeMarket));Assert.Equal(FaultVerdict.NotFired,d.Evidence().Single().Verdict);
        var effect=d.Hit(BeforeMarket);Assert.Equal(MissingInputField.Atr14,effect!.Value.MissingField);Assert.Null(d.Hit(BeforeMarket));
        Assert.Equal(2,d.Evidence().Single().ReachedOccurrences);Assert.Equal(FaultVerdict.OutcomeNotObserved,d.Evidence().Single().Verdict);
        d.Observe("missing.atr",FaultObservedOutcome.InputUnavailable,"ActualMarketConditionPolicy.Result");Assert.Equal(FaultVerdict.Matched,d.Evidence().Single().Verdict);
        Assert.Throws<InvalidOperationException>(()=>d.Observe("missing.atr",FaultObservedOutcome.InputUnavailable,"repeat"));
    }
    [Fact]public void Throw_retains_fired_evidence_and_never_rethrows_same_instruction()
    {
        var instruction=new FaultInstruction("unexpected",new(FaultBoundaryPoint.Operator,FaultBoundaryTiming.After,11,1,FaultOperator.TradeSelection,FaultTarget.MorningBull),FaultAction.UnexpectedException,FaultObservedOutcome.TechnicalFailure);
        var d=new FaultScriptDispatcher(Script(instruction));var boundary=new FaultBoundary(instruction.Selector.Point,instruction.Selector.Timing,11,FaultOperator.TradeSelection,FaultTarget.MorningBull);
        Assert.Equal("unexpected",Assert.Throws<InjectedHarnessException>(()=>d.Hit(boundary)).FaultName);
        Assert.True(d.Evidence().Single().Fired);Assert.Null(d.Hit(boundary));d.Observe("unexpected",FaultObservedOutcome.TechnicalFailure,"ActualWorkflowTechnicalFailure");Assert.Equal(FaultVerdict.Matched,d.Evidence().Single().Verdict);
    }
    [Fact]public void Execution_and_verdict_are_separate_and_missing_observation_never_passes()
    {
        var d=new FaultScriptDispatcher(Script(Missing()));Assert.Equal(FaultVerdict.NotReached,d.Evidence().Single().Verdict);
        Assert.Throws<InvalidOperationException>(()=>d.Observe("missing.atr",FaultObservedOutcome.InputUnavailable,"not-fired"));
        d.Hit(BeforeMarket);Assert.True(d.Evidence().Single().Fired);Assert.Equal(FaultVerdict.OutcomeNotObserved,d.Evidence().Single().Verdict);
        d.Observe("missing.atr",FaultObservedOutcome.Succeeded,"actual-result");Assert.Equal(FaultVerdict.Mismatched,d.Evidence().Single().Verdict);
    }
    [Fact]public void Known_rejection_is_a_requested_effect_until_actual_port_outcome_is_observed()
    {
        var d=new FaultScriptDispatcher(Script(new FaultInstruction("reject",new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.Before,11),FaultAction.KnownPrehandoffRejection,FaultObservedOutcome.Rejected)));
        var result=d.Hit(new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.Before,11));Assert.Equal(FaultAction.KnownPrehandoffRejection,result!.Value.Action);
        Assert.Equal(FaultVerdict.OutcomeNotObserved,d.Evidence().Single().Verdict);d.Observe("reject",FaultObservedOutcome.Rejected,"ActualPrehandoffPort.Rejected");Assert.Equal(FaultVerdict.Matched,d.Evidence().Single().Verdict);
    }
    [Fact]public void Fresh_runs_have_repeatable_independent_fault_state()
    {
        var script=Script(Missing(2));var a=new FaultScriptDispatcher(script);var b=new FaultScriptDispatcher(script);
        foreach(var d in new[]{a,b}){d.Hit(BeforeMarket);d.Hit(BeforeMarket);d.Observe("missing.atr",FaultObservedOutcome.InputUnavailable,"ActualMarketPolicy");}
        Assert.Equal(a.Evidence().ToArray(),b.Evidence().ToArray());Assert.Equal(FaultVerdict.NotReached,new FaultScriptDispatcher(script).Evidence().Single().Verdict);
    }
    [Fact]public void Portable_NoFault_and_unmatched_hit_allocate_nothing()
    {
        var d=FaultScriptDispatcher.NoFault;d.Hit(BeforeMarket);var before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<10000;i++)d.Hit(BeforeMarket);Assert.Equal(before,GC.GetAllocatedBytesForCurrentThread());
        var scheduled=new FaultScriptDispatcher(Script(Missing()));var other=BeforeMarket with{Ordinal=12};scheduled.Hit(other);before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<10000;i++)scheduled.Hit(other);Assert.Equal(before,GC.GetAllocatedBytesForCurrentThread());
    }
    [Theory][InlineData(FaultOperator.RegimeDiscovery)][InlineData(FaultOperator.MarketCondition)][InlineData(FaultOperator.TradeSelection)][InlineData(FaultOperator.OrderComposition)][InlineData(FaultOperator.RiskManagement)]
    public void All_five_operators_have_distinct_before_after_selectors(FaultOperator op)
    {
        var instruction=Missing() with{Selector=Missing().Selector with{Operator=op}};var d=new FaultScriptDispatcher(Script(instruction));
        Assert.Null(d.Hit(BeforeMarket with{Operator=op,Timing=FaultBoundaryTiming.After}));Assert.NotNull(d.Hit(BeforeMarket with{Operator=op}));
    }
    [Fact]public void Duplicate_and_cancel_are_scoped_effects_requiring_actual_normal_port_observation()
    {
        var d=new FaultScriptDispatcher(Script(new FaultInstruction("duplicate",new(FaultBoundaryPoint.Capture,FaultBoundaryTiming.Before,11),FaultAction.DuplicateTrigger,FaultObservedOutcome.DuplicateSuppressed),
            new FaultInstruction("cancel",new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.Before,11),FaultAction.Cancel,FaultObservedOutcome.Cancelled)));
        Assert.Equal(FaultAction.DuplicateTrigger,d.Hit(new(FaultBoundaryPoint.Capture,FaultBoundaryTiming.Before,11))!.Value.Action);
        Assert.Equal(FaultAction.Cancel,d.Hit(new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.Before,11))!.Value.Action);
        Assert.All(d.Evidence(),e=>Assert.Equal(FaultVerdict.OutcomeNotObserved,e.Verdict));
        d.Observe("duplicate",FaultObservedOutcome.DuplicateSuppressed,"Component.Test.NormalPortResult");d.Observe("cancel",FaultObservedOutcome.Cancelled,"Component.Test.CancellationResult");
        Assert.All(d.Evidence(),e=>Assert.Equal(FaultVerdict.Matched,e.Verdict));
    }
    [Fact]public void Unsupported_duplicate_cancel_and_posthandoff_selectors_are_rejected()
    {
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(new FaultInstruction("duplicate",new(FaultBoundaryPoint.Source,FaultBoundaryTiming.Before,11),FaultAction.DuplicateTrigger,FaultObservedOutcome.DuplicateSuppressed))));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(new FaultInstruction("cancel",new(FaultBoundaryPoint.Source,FaultBoundaryTiming.After,11),FaultAction.Cancel,FaultObservedOutcome.Cancelled))));
        Assert.Throws<InvalidDataException>(()=>new FaultScriptDispatcher(Script(new FaultInstruction("unexpected",new(FaultBoundaryPoint.Handoff,FaultBoundaryTiming.After,11),FaultAction.UnexpectedException,FaultObservedOutcome.TechnicalFailure))));
    }
}
