using System.Collections.Immutable;
namespace Ifm.InMemoryCSharp;
public enum FaultPoint { BeforeSource, AfterSource, BeforeCapture, BeforeOperator, BeforeAudit, BeforeHandoff }
public readonly record struct NamedFault(string Name,FaultPoint Point,long Ordinal,Action Action);
/// <summary>Finite fault schedule, indexed once. NoFault and unmatched hits allocate nothing.</summary>
public sealed class FaultDispatcher
{
    readonly Dictionary<(FaultPoint,long),ImmutableArray<NamedFault>>? faults;
    public static FaultDispatcher NoFault{get;}=new();
    FaultDispatcher(){}
    public FaultDispatcher(IEnumerable<NamedFault> schedule)
    {
        var array=schedule.ToArray();if(array.Length>256||array.Any(f=>string.IsNullOrWhiteSpace(f.Name)||f.Ordinal<=0||f.Action is null)||array.Select(f=>f.Name).Distinct(StringComparer.Ordinal).Count()!=array.Length)
            throw new ArgumentException("Finite uniquely named fault schedule required.");
        faults=array.GroupBy(f=>(f.Point,f.Ordinal)).ToDictionary(g=>g.Key,g=>g.ToImmutableArray());
    }
    public void Hit(FaultPoint point,long ordinal)
    {if(faults is null||!faults.TryGetValue((point,ordinal),out var list))return;foreach(var fault in list)fault.Action();}
}
