using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ifm.InMemoryCSharp;

public enum FaultBoundaryPoint { Source, Capture, Operator, Audit, Handoff }
public enum FaultBoundaryTiming { Before, After }
public enum FaultOperator { None, RegimeDiscovery, MarketCondition, TradeSelection, OrderComposition, RiskManagement }
public enum FaultTarget { None, MorningBull, MorningBear, AfternoonBullFade, AfternoonBearExtension }
public enum FaultAction { MissingInput, KnownPrehandoffRejection, UnexpectedException, DuplicateTrigger, Cancel }
public enum MissingInputField { None, Atr14, Ema20, Ema50, Ema200, MarketQuote, Configuration, RiskAuthority }
public enum FaultObservedOutcome { InputUnavailable, Rejected, TechnicalFailure, Cancelled, Succeeded, DuplicateSuppressed }
public enum FaultVerdict { NotReached, NotFired, OutcomeNotObserved, Matched, Mismatched }

/// <summary>Actual hit identity. Operator boundaries must identify the genuine policy being invoked.</summary>
public readonly record struct FaultBoundary(FaultBoundaryPoint Point,FaultBoundaryTiming Timing,long Ordinal,
    FaultOperator Operator=FaultOperator.None,FaultTarget Target=FaultTarget.None);
public sealed record FaultSelector(FaultBoundaryPoint Point,FaultBoundaryTiming Timing,long Ordinal,int Occurrence=1,
    FaultOperator Operator=FaultOperator.None,FaultTarget Target=FaultTarget.None);
public sealed record FaultInstruction(string Name,FaultSelector Selector,FaultAction Action,
    FaultObservedOutcome ExpectedOutcome,MissingInputField MissingField=MissingInputField.None);
public sealed record FaultScript(string Schema,ImmutableArray<FaultInstruction> Faults)
{
    public const string Version="IFM.InMemoryFaultScript.v1";
    public static FaultScript Parse(ReadOnlySpan<byte> json)
    {
        if(json.Length is <1 or >65536)throw new InvalidDataException("IM.FAULT.SCRIPT_BYTE_LIMIT");
        var script=JsonSerializer.Deserialize<FaultScript>(json,JsonOptions())??throw new InvalidDataException("IM.FAULT.NULL_SCRIPT");
        Validate(script);return script;
    }
    public static JsonSerializerOptions JsonOptions()
    {
        var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=12,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues:false));return options;
    }
    public static void Validate(FaultScript script)
    {
        if(script.Schema!=Version||script.Faults.IsDefault||script.Faults.Length>64)throw new InvalidDataException("IM.FAULT.SCRIPT_SHAPE");
        var names=new HashSet<string>(StringComparer.Ordinal);var selectors=new HashSet<FaultSelector>();
        foreach(var f in script.Faults)
        {
            if(f is null||f.Selector is null||f.Name is not{Length:>=1 and <=96}||!f.Name.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or '-')||!names.Add(f.Name)||!selectors.Add(f.Selector))
                throw new InvalidDataException("IM.FAULT.NAME_OR_DUPLICATE");
            var s=f.Selector;
            if(!Enum.IsDefined(s.Point)||!Enum.IsDefined(s.Timing)||!Enum.IsDefined(s.Operator)||!Enum.IsDefined(s.Target)||!Enum.IsDefined(f.Action)||!Enum.IsDefined(f.MissingField)||!Enum.IsDefined(f.ExpectedOutcome)||s.Ordinal<=0||s.Occurrence is <1 or >1024||
                (s.Point==FaultBoundaryPoint.Operator)!=(s.Operator!=FaultOperator.None)||
                (s.Point==FaultBoundaryPoint.Operator&&s.Target==FaultTarget.None))throw new InvalidDataException("IM.FAULT.SELECTOR");
            if(f.Action==FaultAction.MissingInput&&(f.MissingField==MissingInputField.None||s.Timing!=FaultBoundaryTiming.Before||f.ExpectedOutcome!=FaultObservedOutcome.InputUnavailable))
                throw new InvalidDataException("IM.FAULT.MISSING_INPUT_BINDING");
            if(f.Action!=FaultAction.MissingInput&&f.MissingField!=MissingInputField.None)throw new InvalidDataException("IM.FAULT.UNEXPECTED_FIELD");
            if(f.Action==FaultAction.KnownPrehandoffRejection&&(s.Point!=FaultBoundaryPoint.Handoff||s.Timing!=FaultBoundaryTiming.Before||f.ExpectedOutcome!=FaultObservedOutcome.Rejected))
                throw new InvalidDataException("IM.FAULT.PREHANDOFF_SCOPE");
            if(f.Action==FaultAction.UnexpectedException&&f.ExpectedOutcome!=FaultObservedOutcome.TechnicalFailure)throw new InvalidDataException("IM.FAULT.EXCEPTION_OUTCOME");
            if(s.Point==FaultBoundaryPoint.Handoff&&s.Timing==FaultBoundaryTiming.After)throw new InvalidDataException("IM.FAULT.POST_HANDOFF_UNSUPPORTED");
            if(f.Action==FaultAction.DuplicateTrigger&&(s.Point!=FaultBoundaryPoint.Capture||s.Timing!=FaultBoundaryTiming.Before||f.ExpectedOutcome!=FaultObservedOutcome.DuplicateSuppressed))
                throw new InvalidDataException("IM.FAULT.DUPLICATE_SCOPE");
            if(f.Action==FaultAction.Cancel&&(s.Timing!=FaultBoundaryTiming.Before||f.ExpectedOutcome!=FaultObservedOutcome.Cancelled))
                throw new InvalidDataException("IM.FAULT.CANCEL_SCOPE");
        }
    }
}
public readonly record struct FaultEffect(string Name,FaultAction Action,MissingInputField MissingField);
public sealed record FaultEvidence(string Name,FaultSelector Requested,bool Reached,int ReachedOccurrences,bool Fired,
    FaultObservedOutcome? ObservedOutcome,string? ObservedAt,FaultVerdict Verdict);
public sealed class InjectedHarnessException(string faultName):Exception("IM.FAULT.INJECTED_UNEXPECTED: "+faultName)
{public string FaultName{get;}=faultName;}

/// <summary>Fresh per-run, bounded fault state. Execution evidence is independent from the expected-result verdict.</summary>
public sealed class FaultScriptDispatcher
{
    readonly object gate=new();readonly ImmutableArray<FaultInstruction> instructions;
    readonly Dictionary<FaultBoundary,int[]>? index;readonly int[] occurrences;readonly bool[] fired;
    readonly FaultObservedOutcome?[] observed;readonly string?[] observedAt;
    public static FaultScriptDispatcher NoFault{get;}=new(new(FaultScript.Version,[]));
    public FaultScriptDispatcher(FaultScript script)
    {
        FaultScript.Validate(script);instructions=script.Faults;occurrences=new int[instructions.Length];fired=new bool[instructions.Length];
        observed=new FaultObservedOutcome?[instructions.Length];observedAt=new string?[instructions.Length];
        if(instructions.IsEmpty)return;
        index=instructions.Select((f,i)=>(Boundary:new FaultBoundary(f.Selector.Point,f.Selector.Timing,f.Selector.Ordinal,f.Selector.Operator,f.Selector.Target),Index:i))
            .GroupBy(p=>p.Boundary).ToDictionary(g=>g.Key,g=>g.Select(p=>p.Index).ToArray());
    }
    public FaultEffect? Hit(in FaultBoundary boundary)
    {
        // NoFault has no lock, dictionary lookup, callback, evidence allocation or state mutation.
        if(index is null||!index.TryGetValue(boundary,out var matching))return null;
        lock(gate)
        {
            int selected=-1;
            foreach(var i in matching)
            {
                if(fired[i])continue;
                occurrences[i]++;
                if(occurrences[i]==instructions[i].Selector.Occurrence){fired[i]=true;selected=i;}
            }
            if(selected<0)return null;
            var instruction=instructions[selected];
            // Persist firing in retained run state before throwing; cancellation/exception cannot erase it.
            if(instruction.Action==FaultAction.UnexpectedException)throw new InjectedHarnessException(instruction.Name);
            return new(instruction.Name,instruction.Action,instruction.MissingField);
        }
    }
    public void Observe(string name,FaultObservedOutcome actual,string at)
    {
        if(!Enum.IsDefined(actual)||string.IsNullOrWhiteSpace(at)||at.Length>128)throw new ArgumentException("Bounded actual outcome location required.");
        lock(gate)
        {
            var i=-1;for(int n=0;n<instructions.Length;n++)if(instructions[n].Name==name){i=n;break;}
            if(i<0||!fired[i])throw new InvalidOperationException("IM.FAULT.OBSERVATION_WITHOUT_FIRE");
            if(observed[i] is not null)throw new InvalidOperationException("IM.FAULT.OUTCOME_ALREADY_RECORDED");
            observed[i]=actual;observedAt[i]=at;
        }
    }
    public ImmutableArray<FaultEvidence> Evidence()
    {
        lock(gate)
        {
            var result=ImmutableArray.CreateBuilder<FaultEvidence>(instructions.Length);
            for(int i=0;i<instructions.Length;i++)
            {
                var verdict=occurrences[i]==0?FaultVerdict.NotReached:!fired[i]?FaultVerdict.NotFired:observed[i] is null?FaultVerdict.OutcomeNotObserved:
                    observed[i]==instructions[i].ExpectedOutcome?FaultVerdict.Matched:FaultVerdict.Mismatched;
                result.Add(new(instructions[i].Name,instructions[i].Selector,occurrences[i]>0,occurrences[i],fired[i],observed[i],observedAt[i],verdict));
            }
            return result.MoveToImmutable();
        }
    }
}
