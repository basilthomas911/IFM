using System.Collections.Concurrent;
using Ifm.SnapshotFinancialOwnedInvocation;
using Ifm.SnapshotFinancialNormalRoot;
using Ifm.SnapshotPreparedHistoryOwner;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
namespace Ifm.SnapshotFinancialAggregateAdapter;
/// <summary>Construction never launches native or actors. Every acquired original resource is retained before the next operation.</summary>
internal sealed class FinancialConstructionOwnership(FinancialOwnedSubject subject,string mutable,Guid workerToken,WorkerPinnedFile adapterPackage)
{
 internal FinancialPretradeAdmission? Admission;internal AttemptSupervisor? Owner;internal bool OwnOwner;internal FinancialOwnedWorkerControl? Control;internal bool OwnControl;internal IDisposable? Protocol;internal IDisposable? Package;internal IDisposable? Observations;internal SnapshotFinancialClock? Clock;internal FinancialPhysicalLease? Physical;internal PreparedReadOnlySourceScope? Held;internal PinnedOriginalPreparedOwner? Original;internal Ifm.SnapshotFinancialPostgres.FinancialEstablishedPostgres? Postgres;internal FinancialRootFacade? Root;internal CaseAccessSession? Access;
 static readonly ConcurrentDictionary<Guid,FinancialConstructionOwnership> retained=[];readonly List<Task> actualDisposals=[];
 internal async Task<Exception> FailAsync(Exception primary)
 {
  // Capture synchronously before any cleanup task/await can race the original construction exception.
  try{var initial=Path.Combine(mutable,"pretrade-construction-primary-failure.json");if(!File.Exists(initial))WorkerV2Files.WriteImmutable(initial,new{Subject=subject,WorkerToken=workerToken,AdapterPackage=adapterPackage,Primary=FinancialConstructionPrimaryFailure.Capture(primary)});}
  catch(Exception evidenceFailure){primary.Data["ConstructionPrimaryEvidenceFailure"]=evidenceFailure.ToString();}
  var errors=new List<string>();var token=Owner?.CleanupToken??CancellationToken.None;
  async Task Step(Func<Task> action){try{var actual=action();actualDisposals.Add(actual);if(Owner is{} owner)owner.TrackExpectedWait(actual);await actual.WaitAsync(token);}catch(Exception error){errors.Add(error.ToString());}}
  if(Root is not null)await Step(()=>Root.DisposeAsync().AsTask());
  if(Observations is not null)try{Observations.Dispose();}catch(Exception e){errors.Add(e.ToString());}
  if(Postgres is not null)await Step(()=>Postgres.DisposeAsync().AsTask());
  if(Original is not null)try{Original.Dispose();}catch(Exception e){errors.Add(e.ToString());}
  if(Held is not null)await Step(()=>Held.DisposeAsync().AsTask());
  if(Clock is not null)await Step(()=>Clock.DisposeAsync().AsTask());
  if(OwnControl&&Control is not null)await Step(()=>Control.StopControlObservationAsync(token).AsTask());
  Physical?.Stop();bool joined=false;
  if(OwnOwner&&Owner is not null)try{joined=await Owner.JoinAsync(CancellationToken.None);}catch(Exception error){errors.Add(error.ToString());}
  else joined=true;
  joined=joined&&actualDisposals.All(t=>t.IsCompleted)&&errors.Count==0;
  if(joined){try{Physical?.ReleaseAfterActualJoin();Package?.Dispose();Access?.Dispose();Protocol?.Dispose();Admission?.Dispose();}catch(Exception error){errors.Add(error.ToString());joined=false;}}
  if(!joined)retained[subject.RunId]=this;
  var path=Path.Combine(mutable,"pretrade-construction-cleanup.json");try{if(!File.Exists(path))WorkerV2Files.WriteImmutable(path,new{Version=1,Contract="FinancialConstructionCleanup.v1",Subject=subject,WorkerToken=workerToken,ActualChild=WorkerV2Files.CurrentProcess(),AdapterPackage=adapterPackage,Primary=FinancialConstructionPrimaryFailure.Capture(primary),ConstructionOnly=true,NativeOrActorStartupEntered=false,ActualDisposalsJoined=joined,OriginalResourcesRetained=!joined,Errors=errors.ToArray(),Supervision=Owner?.Snapshot()});}catch(Exception error){errors.Add(error.ToString());retained[subject.RunId]=this;joined=false;}
  if(joined&&OwnOwner)Owner?.Dispose();
  return new FinancialConstructionException(primary,subject,!joined,errors.ToArray());
 }
}
public sealed class FinancialConstructionException(Exception primary,FinancialOwnedSubject subject,bool retained,string[] cleanupErrors):Exception("Financial owner construction failed; actual original resources "+(retained?"remain retained":"were joined"),primary)
{public FinancialOwnedSubject Subject{get;}=subject;public bool OriginalResourcesRetained{get;}=retained;public string[] CleanupErrors{get;}=cleanupErrors;}
