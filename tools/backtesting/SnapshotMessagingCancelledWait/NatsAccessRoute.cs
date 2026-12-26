using NATS.Client.Core;
using NATS.Client.JetStream;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;
public static class NatsAccessRoute {
 sealed record Bound(string Route,string? Resource);
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object,Bound> Routes=new();
 public static async ValueTask<T> InvokeBoundAsync<T>(object parent,Func<ValueTask<T>> operation){var route=Of(parent);var result=await NormalEffectAccess.InvokeAsync("nats-wire",route,"write",operation).ConfigureAwait(false);if(result is not null&&!typeof(T).IsValueType)Bind(result,route);return result;}
 public static async IAsyncEnumerable<T> Enumerate<T>(object owner,Func<IAsyncEnumerable<T>> operation,[System.Runtime.CompilerServices.EnumeratorCancellation]CancellationToken token=default)
 {
  token.ThrowIfCancellationRequested();
  var route=Of(owner);if(NormalEffectAccess.Active){if(!Routes.TryGetValue(owner,out var identity)||identity.Resource is null)throw new CaseAccessException("ACCESS.NATS.CONSUMER_IDENTITY_MISSING");NormalEffectAccess.RequireNats(route,owner is INatsJSConsumer?"consume":"consumer-list",identity.Resource);}
  using var access=NormalEffectAccess.Begin("nats-wire",route,"subscribe");access?.Fence();await using var reader=operation().GetAsyncEnumerator(token);access?.EndActivity();
  while(true){token.ThrowIfCancellationRequested();bool more;using(var step=owner is INatsJSConsumer?NormalEffectAccess.BeginExpectedEventWait("nats-wire",route,"subscribe"):NormalEffectAccess.Begin("nats-wire",route,"subscribe")){access?.Fence();more=await reader.MoveNextAsync().ConfigureAwait(false);access?.Fence();step?.Complete();}if(!more)break;if(reader.Current is object item)Bind(item,route);yield return reader.Current;}access?.Complete();
 }
 static void Bind(object result,string route){var resource=result switch {INatsJSConsumer c=>c.Info.StreamName+"."+c.Info.Name,INatsJSStream s=>s.Info.Config.Name,_=>null};Routes.GetValue(result,_=>new(route,resource));}
 public static string Of<T>(INatsJSMsg<T> message)=>Of(message.Connection!);
 public static string Of<T>(NatsMsg<T> message)=>Of(message.Connection!);
 public static string Of(object client){if(!NormalEffectAccess.Active)return "nats://inactive";if(Routes.TryGetValue(client,out var bound))return bound.Route;var c=client switch {INatsConnection v=>v,INatsClient v=>v.Connection,INatsJSContext v=>v.Connection,_=>throw new CaseAccessException("ACCESS.NATS.UNSUPPORTED_CONTEXT")};return c.Opts.Url.TrimEnd('/')+"/"+c.Opts.AuthOpts.Username;}
}
