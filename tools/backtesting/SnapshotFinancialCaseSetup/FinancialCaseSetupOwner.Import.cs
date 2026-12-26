using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Domain.Portfolio.Shared.Financial;
using TomasAI.IFM.Domain.Reference.ParameterSets.Model;
using TomasAI.IFM.Domain.Reference.ParameterSets.Assignment.Command.Model;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Domain.Reference.Shared.StrategyCatalog;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Shared.EventModelActor;
namespace Ifm.SnapshotFinancialCaseSetup;
public sealed partial class FinancialCaseSetupOwner
{
 public async Task<FinancialCaseSetupReceipt> ImportAsync(FinancialCaseSetupInput input,CancellationToken token)
 {
  Validate(input);subject.RequireCurrent(clock);if(subject!=input.Subject||!openingAuthority.IsBoundTo(subject,CreateGrant(input)))throw new InvalidDataException("FINANCIAL.SETUP.IMMUTABLE_SCOPE_OR_AUTHORITY_MISMATCH");
  ValidateImportData(input.ParameterVersions,input.CatalogPins,input.AssignmentScope,input.AssignedRoot);
  // Read actual published catalog dependencies before any opening capital is posted.
  foreach(var pin in input.CatalogPins){var actual=await databases.ConfigurationDb.GetStrategyCatalogAsync(pin.Key,token).ConfigureAwait(false);if(actual?.Status!=CatalogLifecycleStatus.Published||actual.ContentHash!=pin.ContentHash)throw new InvalidOperationException("FINANCIAL.SETUP.ACTUAL_PUBLISHED_CATALOG_REQUIRED:"+pin.Key);}
  var receipts=new List<FinancialCaseParameterReceipt>();
  foreach(var item in input.ParameterVersions){subject.RequireCurrent(clock);var value=item.Version;var reference=value.Reference;Guid Operation(string phase)=>new(SHA256.HashData(Encoding.UTF8.GetBytes($"FinancialCaseParameterImport.v1/{subject.RunId:N}/{subject.ControlGeneration}/{input.FrozenInputSha256}/{item.StepId}/{phase}")).AsSpan(0,16));
   var createId=Operation("create");var publishId=Operation("publish");
   var create=new CreateParameterSetCommand{CommandId=createId,EntityId=new(reference.SetId),ExpectedRevision=0,Version=1,ComponentCode=reference.ComponentCode,Name=value.Name,Description=value.Description,SchemaVersion=value.SchemaVersion,Parameters=value.Parameters};
   Require(await parameters.CreateAsync(create,token).ConfigureAwait(false),"import typed parameter draft");
   var publish=new PublishParameterVersionCommand{CommandId=publishId,EntityId=new(reference.SetId),ExpectedRevision=1,Version=1,ComponentCode=reference.ComponentCode,Name=value.Name,Description=value.Description,SchemaVersion=value.SchemaVersion};
   Require(await parameters.PublishAsync(publish,token).ConfigureAwait(false),"publish typed parameter version");
   var observed=await parameters.VersionAsync(reference,token).ConfigureAwait(false);var current=await parameters.StateAsync(reference.SetId,token).ConfigureAwait(false);var operation=current.Value?.Operations.SingleOrDefault(x=>x.OperationId==publishId);
   if(!observed.Success||observed.Value is not{Status:ParameterVersionStatus.Published,Parameters:{} original} committed||committed.Reference!=reference||ParameterValueCodec.Hash(original)!=reference.PayloadSha256||!current.Success||operation?.Revision!=2||operation.RequestSha256!=ParameterMutationModel.RequestHash(publish))throw new InvalidDataException("FINANCIAL.SETUP.COMMITTED_PARAMETER_RECEIPT_MISMATCH");
   receipts.Add(new(item.StepId,createId,publishId,reference,current.Value!.Revision));
  }
  if(input.AssignmentScope is{} scope)
  {
   var reference=input.AssignedRoot??throw new InvalidDataException("FINANCIAL.SETUP.ASSIGNMENT_REFERENCE_REQUIRED");
   if(!receipts.Any(r=>r.Reference==reference))throw new InvalidDataException("FINANCIAL.SETUP.ASSIGNMENT_MUST_USE_IMPORTED_PUBLICATION");
   var id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"FinancialCaseAssignment.v1/{subject.RunId:N}/{subject.ControlGeneration}/{input.FrozenInputSha256}")).AsSpan(0,16));
   Require(await parameters.AssignAsync(new(){CommandId=id,EntityId=new(ParameterAssignmentPolicyModel.AssignmentId(scope)),Scope=scope,Reference=reference,ExpectedRevision=0},token).ConfigureAwait(false),"assign exact imported root");
   var assignment=await parameters.AssignmentAsync(scope,token).ConfigureAwait(false);if(!assignment.Success||assignment.Value?.Assignment is not{Enabled:true} observed||observed.Reference!=reference||observed.Scope!=scope||observed.Revision!=1)throw new InvalidDataException("FINANCIAL.SETUP.ACTUAL_ASSIGNMENT_RECEIPT_MISMATCH");
  }
  else if(input.AssignedRoot is not null)throw new InvalidDataException("FINANCIAL.SETUP.ASSIGNMENT_SCOPE_REQUIRED");
  // Existing normal source/ledger APIs perform all material writes and qualification.
  var opening=await PrepareBookAsync(input,token).ConfigureAwait(false);
  _=actors;_=transactions; // Explicit normal owner ports retained for the separately qualified deployment/plan phase.
  return new(subject,opening,receipts.ToArray(),false,["Genuine assigned deployment and original published event must be resolved before plan binding.","Actual native source anchor, finite monitor and existing single actor must independently initialize before handoff."]);
 }
 public static void ValidateImportData(FinancialCaseParameterInput[] versions,FinancialCaseCatalogPin[] pins,ParameterAssignmentScope? scope,ParameterVersionRef? assignedRoot)
 {
  ArgumentNullException.ThrowIfNull(versions);ArgumentNullException.ThrowIfNull(pins);
  if(versions.Length>16||versions.Any(p=>p is null)||versions.Select(p=>p.StepId).Distinct(StringComparer.Ordinal).Count()!=versions.Length||pins.Length!=4||pins.Any(p=>p is null||p.ContentHash is not{Length:64}||!p.ContentHash.All(char.IsAsciiHexDigitLower))||pins.Select(p=>p.Key).Distinct().Count()!=4)throw new InvalidDataException("FINANCIAL.SETUP.EXPLICIT_PARAMETER_AND_CATALOG_ROSTER");
  if(!Enum.GetValues<EsDailyStrategyKind>().Select(EsDailyPolicyIds.ExecutionDeployment).ToHashSet().SetEquals(pins.Select(p=>p.Key)))throw new InvalidDataException("FINANCIAL.SETUP.EXACT_FOUR_ES_DAILY_CATALOGS_REQUIRED");
  foreach(var item in versions){var value=item.Version;var reference=value?.Reference;if(string.IsNullOrWhiteSpace(item.StepId)||reference is null||reference.SetId==Guid.Empty||reference.Version!=1||value!.Parameters is null||reference.PayloadSha256!=ParameterValueCodec.Hash(value.Parameters)||value.Parameters.SetId!=reference.SetId||reference.Version!=value.Parameters.Version)throw new InvalidDataException("FINANCIAL.SETUP.PARAMETER_INPUT_INVALID");}
  if(versions.Select(p=>p.Version.Reference.SetId).Distinct().Count()!=versions.Length)throw new InvalidDataException("FINANCIAL.SETUP.DUPLICATE_PARAMETER_AGGREGATE");
  if((scope is null)!=(assignedRoot is null))throw new InvalidDataException("FINANCIAL.SETUP.ASSIGNMENT_PAIR_REQUIRED");
  if(scope is not null){var match=versions.SingleOrDefault(p=>p.Version.Reference==assignedRoot)??throw new InvalidDataException("FINANCIAL.SETUP.ASSIGNMENT_MUST_USE_IMPORTED_PUBLICATION");ParameterAssignmentPolicyModel.Validate(scope,match.Version);_=ParameterAssignmentPolicyModel.AssignmentId(scope);}
 }
}
