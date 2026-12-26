using Microsoft.Extensions.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Shared.Time;
namespace Ifm.SnapshotPreparedHistoryOwner;
/// <summary>Nonfinancial emulator-route declaration bound to held original inputs and their actual original owner.
/// It exposes no broker or grant, performs no ledger work and cannot claim Paper/protection readiness.</summary>
public sealed class PreparedHistoryReadOnlyRoute
{
 readonly AttemptSupervisor owner;readonly TimeProvider clock;readonly PreparedReadOnlySourceScope sources;
 readonly Guid run,clockGeneration;readonly long controlGeneration;readonly string recipe;
 public string EnvironmentName=>"Backtesting";public string BrokerRoute=>"Emulator";public bool FinancialReady=>false;
 PreparedHistoryReadOnlyRoute(AttemptSupervisor owner,TimeProvider clock,PreparedReadOnlySourceScope sources,Guid run,Guid generation)
 {this.owner=owner;this.clock=clock;this.sources=sources;this.run=run;clockGeneration=generation;controlGeneration=owner.Identity.Generation??throw new UnauthorizedAccessException("PREPARED.ROUTE.CONTROL_GENERATION_REQUIRED");recipe=sources.Receipt.RecipeSha256;}
 public static PreparedHistoryReadOnlyRoute Create(AttemptSupervisor owner,TimeProvider clock,IHostEnvironment environment,PreparedReadOnlySourceScope sources)
 {
  ArgumentNullException.ThrowIfNull(owner);ArgumentNullException.ThrowIfNull(clock);ArgumentNullException.ThrowIfNull(environment);ArgumentNullException.ThrowIfNull(sources);
  sources.RequireCurrent();owner.RequireAdmission();
  if(!environment.IsEnvironment("Backtesting")||clock is not IMessageFrameClockIdentity{RunId:{} run,Generation:{} generation}||run==Guid.Empty||generation==Guid.Empty||run!=owner.Identity.RunId||sources.Receipt.RunId!=run||sources.Receipt.ControlGeneration!=owner.Identity.Generation||sources.Receipt.SourceGeneration!=generation||sources.Receipt.FinancialReady)
   throw new UnauthorizedAccessException("PREPARED.ROUTE.ACTUAL_NONFINANCIAL_OWNER_REQUIRED");
  return new(owner,clock,sources,run,generation);
 }
 public void RequireCurrent(TimeProvider actualClock,PreparedReadOnlySourceScope actualSources,Guid actualRun,Guid actualGeneration)
 {
  sources.RequireCurrent();owner.RequireAdmission();
  if(!ReferenceEquals(actualClock,clock)||!ReferenceEquals(actualSources,sources)||actualRun!=run||actualGeneration!=clockGeneration||owner.Identity.RunId!=run||owner.Identity.Generation!=controlGeneration||sources.Receipt.RecipeSha256!=recipe||clock is not IMessageFrameClockIdentity identity||identity.RunId!=run||identity.Generation!=clockGeneration)
   throw new UnauthorizedAccessException("PREPARED.ROUTE.CURRENT_OWNER_OR_INPUT_RECIPE_CHANGED");
 }
}

