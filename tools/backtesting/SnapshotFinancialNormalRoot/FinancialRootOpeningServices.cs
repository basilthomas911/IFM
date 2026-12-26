using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation.Selection;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Financial;
namespace Ifm.SnapshotFinancialNormalRoot;
/// <summary>Closed late binding to the actual facade. No caller-supplied executor or protection verdict.</summary>
internal sealed class FinancialRootOpeningServices:IEsDailySnapshotProtectionAdmission
{
 readonly object sync=new();readonly int maximumItems;readonly long maximumBytes;long bytes;
 readonly List<EsDailySnapshotOpeningReceipt> receipts=[];FinancialRootFacade? facade;
 internal EsDailySnapshotOpeningHandoff Handoff{get;}
 internal FinancialRootOpeningServices(SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner)
 {
  if(profile.Resources.Sha256!=owner.Profile.Sha256)throw new InvalidDataException("FINANCIAL.ROOT.OPENING_ORIGINAL_OWNER_REQUIRED");
  maximumItems=profile.Manifest.Collector.MaximumItems;maximumBytes=profile.Manifest.Collector.MaximumBytes;
  Handoff=new(new EsDailySnapshotOpeningPreparation(),profile.Capability,maximumItems,maximumBytes,Observe,
   profile.Capability.AllowFinancialCommit?DispatchAsync:null,profile.Capability.AllowFinancialCommit?this:null);
 }
 internal void Bind(FinancialRootFacade actual){lock(sync){if(facade is not null)throw new InvalidOperationException("FINANCIAL.ROOT.OPENING_BINDING_ONE_SHOT");facade=actual;}}
 FinancialRootFacade Actual(){lock(sync)return facade??throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_FACADE_NOT_BOUND");}
 ValueTask<TomasAI.IFM.Domain.Portfolio.Execution.EsDaily.Command.Actor.EsDailySubmissionResult> DispatchAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)=>Actual().DispatchActualProtectedOpeningAsync(input,token);
 public ValueTask<EsDailySnapshotProtectionAdmission> AcquireAsync(EsDailySnapshotRiskInputEnvelope input,CancellationToken token)=>Actual().AcquireActualOpeningProtectionAsync(input,token);
 void Observe(EsDailySnapshotOpeningReceipt receipt)
 {
  lock(sync){if(receipts.Count>=maximumItems||receipt.PreparedRequest.Length>maximumBytes-bytes)throw new InvalidOperationException("FINANCIAL.ROOT.ACTUAL_OPENING_RECEIPT_CAPACITY");receipts.Add(receipt);bytes+=receipt.PreparedRequest.Length;}
 }
 internal ImmutableArray<EsDailySnapshotOpeningReceipt> Read(){lock(sync)return receipts.ToImmutableArray();}
 internal static void Install(IServiceCollection services,SnapshotRuntimeProfileBinding profile,AttemptSupervisor owner)
 {
  services.AddSingleton<FinancialRootOpeningServices>(_=>new(profile,owner));
  services.AddSingleton<EsDailySnapshotSelectionCoordinator>(_=>new SnapshotSelectionLeaseOwner(profile,owner).CreateCoordinator(_.GetRequiredService<EsDailyCanonicalLimits>()));
  services.AddSingleton<IEsDailySnapshotSelectionBinding>(p=>p.GetRequiredService<EsDailySnapshotSelectionCoordinator>());
  services.AddSingleton<IEsDailySnapshotPostDecisionHandoff>(p=>p.GetRequiredService<FinancialRootOpeningServices>().Handoff);
 }
}
