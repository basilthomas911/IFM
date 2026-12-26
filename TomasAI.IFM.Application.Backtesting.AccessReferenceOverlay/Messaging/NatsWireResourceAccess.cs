using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>Captures actual SDK arguments once; no payload/header/credential enters audit evidence.</summary>
public static class NatsWireResourceAccess
{
 public static async ValueTask SubjectAsync(object owner,string operation,string subject,Func<string,ValueTask> action)
 {Check(owner,operation,subject);await NormalEffectAccess.InvokeAsync("nats-wire",NatsAccessRoute.Of(owner),operation=="subscribe"?"subscribe":"publish",()=>action(subject)).ConfigureAwait(false);}
 public static async ValueTask<T> SubjectAsync<T>(object owner,string operation,string subject,Func<string,ValueTask<T>> action)
 {Check(owner,operation,subject);return await NormalEffectAccess.InvokeAsync("nats-wire",NatsAccessRoute.Of(owner),operation=="subscribe"?"subscribe":"publish",()=>action(subject)).ConfigureAwait(false);}
 public static async ValueTask<T> StreamAsync<T>(object owner,StreamConfig config,Func<StreamConfig,ValueTask<T>> action)
 {
  Check(owner,"stream-write",config.Name);foreach(var subject in config.Subjects??[])Check(owner,"stream-subject",subject);
  return await NatsAccessRoute.InvokeBoundAsync(owner,()=>action(config)).ConfigureAwait(false);
 }
 public static async ValueTask<T> StreamLookupAsync<T>(object owner,string operation,string stream,Func<string,ValueTask<T>> action)
 {Check(owner,operation,stream);return await NatsAccessRoute.InvokeBoundAsync(owner,()=>action(stream)).ConfigureAwait(false);}
 public static async ValueTask<T> ConsumerAsync<T>(object owner,string stream,ConsumerConfig config,Func<string,ConsumerConfig,ValueTask<T>> action)
 {
  Check(owner,"consumer-write",stream+"."+config.Name);
  if(config.FilterSubject is {Length:>0} filter)Check(owner,"subscribe",filter);
  foreach(var additionalFilter in config.FilterSubjects??[])Check(owner,"subscribe",additionalFilter);
  return await NatsAccessRoute.InvokeBoundAsync(owner,()=>action(stream,config)).ConfigureAwait(false);
 }
 public static async ValueTask<T> ConsumerLookupAsync<T>(object owner,string operation,string stream,string consumer,Func<string,string,ValueTask<T>> action)
 {Check(owner,operation,stream+"."+consumer);return await NatsAccessRoute.InvokeBoundAsync(owner,()=>action(stream,consumer)).ConfigureAwait(false);}
 public static ValueTask MessageAsync<T>(INatsJSMsg<T> message,string operation,Func<ValueTask> action)
 {
  var resource=operation=="reply"?message.ReplyTo:message.Metadata is {} m?m.Stream+"."+m.Consumer:null;
  if(NormalEffectAccess.Active&&resource is null)throw new CaseAccessException("ACCESS.NATS.MESSAGE_IDENTITY_MISSING");
  Check(message.Connection!,operation,resource!);return NormalEffectAccess.InvokeAsync("nats-wire",NatsAccessRoute.Of(message),"publish",action);
 }
 public static ValueTask MessageAsync<T>(NatsMsg<T> message,string operation,Func<ValueTask> action)
 {Check(message.Connection!,operation,message.ReplyTo!);return NormalEffectAccess.InvokeAsync("nats-wire",NatsAccessRoute.Of(message),"publish",action);}
 public static void Check(object owner,string operation,string resource)=>NormalEffectAccess.RequireNats(NatsAccessRoute.Of(owner),operation,resource);
}
