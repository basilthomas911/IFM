using System.Globalization;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
namespace Ifm.SnapshotNativeJournalProjectionAccess;
/// <summary>Only the two genuine source-projector queues inside the original owned NATS account.
/// This extends infrastructure access; it grants no strategy delivery or financial authority.</summary>
public static class NativeJournalProjectionAccess
{
 public const bool StrategyEvaluationPermitted=false,StrategyReplayPermitted=false,FinancialExecutionPermitted=false;
 public const string Projector="EsDailySessionEventProjector";
 public static CaseAccessPolicy Extend(CaseAccessPolicy original,RuntimeBindingRequest owned)
 {
  ArgumentNullException.ThrowIfNull(original);ArgumentNullException.ThrowIfNull(owned);var target=owned.Validate();
  if(original.Version!=1||original.Subject.RunId!=owned.RunId||original.Subject.Generation!=owned.Generation||original.Subject.SubmittedRequestSha256!=owned.RequestSha256||original.Subject.ControllerEpoch<=0||owned.PostgresHost!="127.0.0.1"||owned.PostgresPort!=15432||owned.NatsUrl!="nats://127.0.0.1:14222"||owned.AccountRole!="component-only")throw new InvalidDataException("JOURNAL.PROJECTION_ACCESS.ORIGINAL_OWNED_SOURCE_SUBJECT");
  var route=owned.NatsUrl+"/"+target.RuntimePrincipal;var inbox="_INBOX.IFM_NATIVE_JOURNAL."+owned.RunId.ToString("N")+"."+owned.Generation.ToString(CultureInfo.InvariantCulture)+".>";
  var expected=new HashSet<CaseAccessNatsRule>();void Base(string op,string pattern)=>expected.Add(new(route,op,pattern));
  Base("subscribe","Command.>");Base("subscribe","Query.>");
  foreach(var op in new[]{"request","publish","deliver"}){Base(op,"Command.EsDailyStrategySessionCommand.>");Base(op,"Query.FuturesContractQuery.>");}
  foreach(var op in new[]{"subscribe","deliver","reply","publish"})Base(op,inbox);
  foreach(var command in new[]{"PING","PONG","UNSUB"})Base("maintenance",command);
  var extra=QueueRules(route).ToArray();var extended=new HashSet<CaseAccessNatsRule>(expected.Concat(extra));
  var supplied=original.NatsRules??[];if(supplied.Length!=supplied.Distinct().Count()||!expected.SetEquals(supplied)&&!extended.SetEquals(supplied))throw new InvalidDataException("JOURNAL.PROJECTION_ACCESS.UNEXPECTED_EXISTING_NATS_AUTHORITY");
  var wire=new HashSet<CaseAccessRule>();foreach(var mode in new[]{"connect","read","write"})wire.Add(new("nats-socket",mode,route));wire.Add(new("nats-application","connect",route));foreach(var mode in new[]{"publish","write","subscribe"})wire.Add(new("nats-wire",mode,route));
  if(!wire.SetEquals(original.Rules.Where(r=>r.Capability.StartsWith("nats-",StringComparison.Ordinal))))throw new InvalidDataException("JOURNAL.PROJECTION_ACCESS.FOREIGN_OR_UNBOUNDED_ROUTE");
  if(original.Rules.Any(r=>r.Capability is not("owned-file" or "native-process" or "native-archive" or "postgres-application" or "nats-socket" or "nats-application" or "nats-wire")))throw new InvalidDataException("JOURNAL.PROJECTION_ACCESS.FOREIGN_CAPABILITY");
  return original with{Rules=original.Rules.ToArray(),NatsRules=expected.Concat(extra).ToArray(),ReadOnlyRoots=original.ReadOnlyRoots?.ToArray()};
 }
 static IEnumerable<CaseAccessNatsRule> QueueRules(string route)
 {
  foreach(var lane in new[]{("PROCESS","process"),("REPLAY","replay")}){
   var stream="IFM_"+Projector+"_"+lane.Item1;var subject="ifm.projector."+Projector+"."+lane.Item2;var consumer=stream+"."+Projector+"-"+lane.Item2+"-worker";
   // Selected MessagingInfraV3 validates both high-level SDK resources and actual wire API verbs.
   foreach(var op in new[]{"stream-write","stream-read"})yield return new(route,op,stream);
   yield return new(route,"stream-subject",subject);
   foreach(var op in new[]{"consumer-write","consumer-read","consume","ack"})yield return new(route,op,consumer);
   foreach(var op in new[]{"subscribe","publish","deliver"})yield return new(route,op,subject);
  }
 }
}
