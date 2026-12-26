using System.Reflection;
using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Framework.Messaging.Nats;
namespace Ifm.FinancialPretradeOwner;
public static class CompiledFinancialRoster
{
 public static CaseAccessNatsRule[] Build(WorkerPinnedFile package,string route,Guid run,long generation,FinancialBrokerCallbackScope callbackScope)
 =>Build(package,route,run,generation,callbackScope,false);
 public static CaseAccessNatsRule[] Build(WorkerPinnedFile package,string route,Guid run,long generation,FinancialBrokerCallbackScope callbackScope,bool includePreparedFillAtr)
 {
  WorkerV2Files.Verify(package);var manifest=WorkerV2Files.ReadJson<SnapshotConsumedPackageManifest>(package.Path,16777216);var paths=manifest.Files.Where(p=>p.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(p.Path).StartsWith("TomasAI.IFM.",StringComparison.Ordinal)).Select(p=>p.Path).ToArray();
  var family=new FinancialRootActorRegistry(includePreparedFillAtr).ImplementationTypes.Append(typeof(TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.Command.Actor.IntrinsicTimeStrategyWorkflowCommandActor)).ToHashSet();
  var names=family.Select(t=>t.GetField("ActorName",BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy) is {IsLiteral:true} f ? f.GetRawConstantValue() as string : null).Where(v=>!string.IsNullOrWhiteSpace(v)).ToHashSet(StringComparer.Ordinal);if(names.Count<20)throw new InvalidDataException("PRETRADE.ACCESS.COMPILED_FINANCIAL_ACTOR_NAMES_REQUIRED");
  var full=NormalNatsOwnedRosterBuilder.Build(paths,"");var allowed=new HashSet<NormalOwnedNatsContract>();
  foreach(var c in full.Contracts){var tokens=c.Pattern.Split('.');if(c.Operation is "actor" or "event-actor" or "command-actor"){if(tokens.Length>2&&names.Contains(tokens[1])&&!FinancialBrokerCallbackRoster.OwnsActor(tokens[1])&&!FinancialReferencePreparationRoster.OwnsActor(tokens[1])&&!FinancialFuturesReferenceRoster.OwnsActor(tokens[1])&&!FinancialPreparedAtrRoster.OwnsActor(tokens[1])&&!FinancialOwnedHandlerRoster.OwnsActor(tokens[1]))allowed.Add(c);}else if(c.Operation is "subscribe" or "stream-subject" or "maintenance" or "stream-list")allowed.Add(c);}
  allowed.UnionWith(FinancialBrokerCallbackRoster.Build(callbackScope));
  allowed.UnionWith(FinancialReferencePreparationRoster.Build());
  foreach(var p in full.Projectors){var type=Assembly.LoadFrom(p.AssemblyPath).GetType(p.TypeName);var selected=names.Contains(p.ActorName);for(var t=type;t is not null&&!selected;t=t.BaseType)if(t.IsGenericType&&t.GenericTypeArguments.Any(family.Contains))selected=true;if(!selected)continue;Queue(p.ProjectorName);if(p.SeparateCommittedDelivery)Queue(p.ProjectorName+"_Committed");}
  void Queue(string projector){var method=typeof(NatsJSDurableReplayQueue).GetMethod("CreateSettings",BindingFlags.NonPublic|BindingFlags.Static)??throw new MissingMethodException("Normal queue naming owner required");var settings=method.Invoke(null,[projector,TimeSpan.FromSeconds(1),3])!;var n=settings.GetType().GetProperty("Names")!.GetValue(settings)!;string Name(string key)=>(string)n.GetType().GetProperty(key)!.GetValue(n)!;foreach(var x in new[]{(Name("ProcessStream"),Name("ProcessSubject"),Name("ProcessConsumer")),(Name("ReplayStream"),Name("ReplaySubject"),Name("ReplayConsumer"))}){allowed.Add(new("queue-subject",x.Item2));allowed.Add(new("stream",x.Item1));allowed.Add(new("consumer",x.Item1+"."+x.Item3));}}
  foreach(var service in new[]{"","ifm-snapshot-financial-"+run.ToString("N")+"-"+generation}){var f=NormalNatsCompiledResourceNames.ActorFanout(TomasAI.IFM.Shared.EventModelActor.ActorType.Event,service,"","","");allowed.Add(new("stream",f.Stream));allowed.Add(new("consumer",f.Stream+"."+f.Consumer));}
  foreach(var op in new[]{"subscribe","deliver","reply","publish"})allowed.Add(new(op,"_INBOX.IFM_FINANCIAL."+run.ToString("N")+"."+generation.ToString(System.Globalization.CultureInfo.InvariantCulture)+".>"));
  if(allowed.Count==0||allowed.Any(r=>r.Pattern==">"||r.Pattern.StartsWith("*",StringComparison.Ordinal)))throw new InvalidDataException("PRETRADE.ACCESS.UNBOUNDED_OR_EMPTY_ROSTER");return allowed.OrderBy(x=>x.Operation,StringComparer.Ordinal).ThenBy(x=>x.Pattern,StringComparer.Ordinal).Select(x=>new CaseAccessNatsRule(route,x.Operation,x.Pattern)).ToArray();
 }
}
