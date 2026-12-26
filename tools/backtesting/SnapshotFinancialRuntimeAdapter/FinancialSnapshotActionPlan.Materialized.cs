using System.Text.Json;
using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotFinancialRuntimeAdapter;
public sealed partial class FinancialSnapshotActionPlan
{
 public static FinancialSnapshotActionPlan ReadPrepared(FinancialOwnedInvocationEnvelope envelope,FinancialProtectionNativeRecipe native,
  FinancialPreparedOwners prepared,SnapshotRuntimeProfileBinding binding)
 {
  if(native.Subject!=envelope.Subject||native.ClockAndCausalTape!=envelope.ClockAndCausalTape)throw new InvalidDataException("FINANCIAL.TAPE.EXACT_ADMITTED_RESOURCE_BINDING_REQUIRED");
  var descriptor=FinancialPreparedTemplateRules.Require(envelope,prepared,binding);
  var input=FinancialMaterializedCaseRules.Read<FinancialPreparedSnapshotTemplateInputs>(descriptor.SnapshotTemplateInputs,envelope.Worker.MutableDirectory,MaximumCaseBytes);
  var tape=FinancialMaterializedCaseRules.Read<FinancialSnapshotActionTape>(descriptor.TemplateActions,envelope.Worker.MutableDirectory,MaximumTapeBytes);
  return Validate(tape,envelope.Subject,envelope.Worker.Case,native.OriginalRawSource,native.MaximumRawFrames,input.Snapshots);
 }
 /// <summary>Consumes actual prepared input files without replacing the admitted template
 /// or exposing its expected outcomes to the strategy execution path.</summary>
 public static FinancialSnapshotActionPlan ReadMaterialized(FinancialOwnedInvocationEnvelope envelope,
  FinancialProtectionNativeRecipe native,FinancialPreparedOwners prepared,SnapshotRuntimeProfileBinding binding)
 {
  if(native.Subject!=envelope.Subject||native.ClockAndCausalTape!=envelope.ClockAndCausalTape)
   throw new InvalidDataException("FINANCIAL.TAPE.EXACT_ADMITTED_RESOURCE_BINDING_REQUIRED");
  var descriptor=FinancialMaterializedCaseRules.Require(envelope,prepared,binding);
  var root=envelope.Worker.MutableDirectory;
  var inputs=FinancialMaterializedCaseRules.Read<FinancialMaterializedSnapshotInputs>(descriptor.SnapshotInputs,root,MaximumCaseBytes);
  var tape=FinancialMaterializedCaseRules.Read<FinancialSnapshotActionTape>(descriptor.MaterializedActions,root,MaximumTapeBytes);
  // SnapshotCase remains the original admitted provenance pin. Only the separately
  // qualified descriptor provides the actual snapshot-only inputs and group mapping.
  return Validate(tape,envelope.Subject,envelope.Worker.Case,native.OriginalRawSource,native.MaximumRawFrames,inputs.Snapshots);
 }
}
