namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Runtime;
/// <summary>Synchronous thread-local qualification fence. No allocations on enter/dispose or the permitted path.</summary>
public readonly struct EsDailyRuntimeHotPathScope:IDisposable
{
 [ThreadStatic]static int depth;
 [ThreadStatic]static long forbiddenCalls;
 readonly int enteredDepth,thread;
 EsDailyRuntimeHotPathScope(int enteredDepth){this.enteredDepth=enteredDepth;thread=Environment.CurrentManagedThreadId;}
 public static bool IsActive=>depth!=0;
 public static long ForbiddenCalls=>forbiddenCalls;
 public static EsDailyRuntimeHotPathScope Enter(){if(depth==int.MaxValue)throw new InvalidOperationException("Runtime scope depth exceeded.");return new(++depth);}
 public static void RequireBoundary(string operation){if(depth==0)return;forbiddenCalls++;throw new InvalidOperationException("ES_DAILY.RUNTIME_BOUNDARY_ONLY:"+operation);}
 public void Dispose(){if(enteredDepth==0)return;if(thread!=Environment.CurrentManagedThreadId||depth!=enteredDepth)throw new InvalidOperationException("Runtime scope must be disposed synchronously in nesting order.");depth--;}
}
