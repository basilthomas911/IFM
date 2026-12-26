namespace TomasAI.IFM.Application.Backtesting.Replay;
/// <summary>Async enumeration context for one already bound run. This tags source metadata, never timestamps or clock selection.</summary>
internal static class ReplayOrderingInputScope
{
 static readonly AsyncLocal<ReplayOrderingRuntime?> current=new();internal static ReplayOrderingRuntime? Current=>current.Value;
 internal static IDisposable Enter(ReplayOrderingRuntime? binding){var previous=current.Value;if(previous is not null&&!ReferenceEquals(previous,binding))throw new InvalidOperationException("ORDER.FOREIGN_INPUT_SCOPE");current.Value=binding;return new Scope(()=>current.Value=previous);}
 sealed class Scope(Action close):IDisposable{bool closed;public void Dispose(){if(!closed){closed=true;close();}}}
}
