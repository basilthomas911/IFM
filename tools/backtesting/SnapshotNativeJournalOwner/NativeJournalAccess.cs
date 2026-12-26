using Ifm.SnapshotNativeFeedOwner;
using Ifm.SnapshotNativeJournalRoot;
using Ifm.SnapshotNativeMappingProbe;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotNativeJournalOwner;
/// <summary>Exact runtime account/endpoint and source file scope. No administrator, broker, provider,
/// financial actor or wildcard cross-account destination is added to the normal source role.</summary>
public static class NativeJournalAccess
{
 public static CaseAccessPolicy ObservationPolicy(NativeFeedOwnedRequest native,RuntimeBindingRequest owned)
 {
  var target=owned.Validate();if(owned.RunId!=native.RunId||owned.Generation!=native.Generation||owned.RequestSha256!=native.SubmittedRequestSha256)throw new InvalidDataException("NATIVE.JOURNAL.OBSERVER_SUBJECT");
  var destination=$"postgres://{owned.PostgresHost}:{owned.PostgresPort}/{target.PostgresDatabase}/{target.RuntimePrincipal}";
  return new(1,new(native.RunId,native.Generation,native.ControllerEpoch,native.SubmittedRequestSha256,native.CaseSha256),[new("postgres-application","connect",destination),new("postgres-application","read",destination)],16,16);
 }
 public static CaseAccessPolicy Policy(NativeFeedOwnedRequest native,WorkerPinnedFile admission,WorkerPinnedFile calibration,RuntimeBindingRequest owned)
 {
  var target=owned.Validate();if(owned.RunId!=native.RunId||owned.Generation!=native.Generation||owned.RequestSha256!=native.SubmittedRequestSha256||owned.PostgresHost!="127.0.0.1"||owned.PostgresPort!=15432||owned.NatsUrl!="nats://127.0.0.1:14222")throw new InvalidDataException("NATIVE.JOURNAL.EXACT_PRIVATE_ACCESS_SCOPE_REQUIRED");
  var original=NativeMappingAccess.Policy(native,admission);var rules=original.Rules.ToList();
  rules.Add(new("owned-file","read",calibration.Path,false,calibration.Bytes,calibration.Sha256));
  foreach(var mode in new[]{"read","write","provision"})rules.Add(new("owned-file",mode,target.MutableDirectory,true));
  var pg=$"postgres://127.0.0.1:15432/{target.PostgresDatabase}/{target.RuntimePrincipal}";
  foreach(var mode in new[]{"connect","read","write"})rules.Add(new("postgres-application",mode,pg));
  var route=owned.NatsUrl+"/"+target.RuntimePrincipal;
  foreach(var mode in new[]{"connect","read","write"})rules.Add(new("nats-socket",mode,route));rules.Add(new("nats-application","connect",route));
  foreach(var mode in new[]{"publish","write","subscribe"})rules.Add(new("nats-wire",mode,route));
  var topics=new List<CaseAccessNatsRule>();void Topic(string operation,string pattern)=>topics.Add(new(route,operation,pattern));
  // Normal Core actor transport has one subscription per actor TYPE. Actual publications/deliveries
  // are separately restricted to the two enabled actor names below; the account is fresh and owned.
  Topic("subscribe","Command.>");Topic("subscribe","Query.>");
  foreach(var op in new[]{"request","publish","deliver"}){Topic(op,"Command.EsDailyStrategySessionCommand.>");Topic(op,"Query.FuturesContractQuery.>");}
  foreach(var op in new[]{"subscribe","deliver","reply","publish"})Topic(op,NativeJournalRootRegistration.InboxPrefix(native.RunId,native.Generation)+".>");
  foreach(var value in new[]{"PING","PONG","UNSUB"})Topic("maintenance",value);
  return original with{Rules=rules.Distinct().ToArray(),NatsRules=topics.ToArray(),MaximumReceipts=4096,MaximumCounters=4096};
 }
}
