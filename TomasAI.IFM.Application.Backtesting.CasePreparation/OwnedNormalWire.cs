using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseBindings;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace TomasAI.IFM.Application.Backtesting.CasePreparation;

/// <summary>Exact existing normal Version1 wire data, with authority supplied by the independently fenced Version2 controller.</summary>
public static class OwnedNormalWire
{
 public static JsonObject TargetEnvelope(RuntimeBindingRequest binding)
 {
  var t=DailyFileReplayEnvironmentProfile.Require(binding);
  return new(){["Version"]=1,["Targets"]=new JsonObject{["Identity"]=new JsonObject{["RunId"]=binding.RunId,["Generation"]=binding.Generation},["InfrastructureInstance"]=binding.InfrastructureInstance,["PostgresDatabase"]=t.PostgresDatabase,["ScyllaKeyspace"]=t.ScyllaKeyspace,["RuntimePrincipal"]=t.RuntimePrincipal,["NatsAccount"]=t.NatsAccount,["MutableDirectory"]=t.MutableDirectory}};
 }
 public static string NormalRequestFingerprint(DateOnly start,DateOnly end,decimal capital,string sourceSha,string presetSha)
 {
  if(start>end||capital<=0||!Hash(sourceSha)||!Hash(presetSha))throw new InvalidDataException("PREPARATION.NORMAL_INPUT_INVALID");
  return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',"IFM.Backtesting.Input.v1","ES","Daily","Emulator","1",start.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),end.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),capital.ToString("G29",CultureInfo.InvariantCulture),sourceSha,presetSha))));
 }
 public static JsonObject Invocation(ControlAttempt attempt,RuntimeBindingRequest binding,CompiledReplayEnvelope envelope,WorkerProcessIdentity controller,string generationPath,DateOnly start,DateOnly end,decimal capital)
 {
  var targets=DailyFileReplayEnvironmentProfile.Require(binding);if(binding.RunId!=attempt.RunId||binding.Generation!=attempt.Generation||binding.RequestSha256!=attempt.SubmittedRequestSha256||envelope.BindingRequest!=binding||!envelope.CoverageValidated)throw new InvalidDataException("PREPARATION.ATTEMPT_MISMATCH");
  return Invocation(attempt,binding,envelope.DatasetSha256,envelope.PresetSha256,controller,generationPath,start,end,capital);
 }
 public static JsonObject Invocation(ControlAttempt attempt,RuntimeBindingRequest binding,string sourceSha,string presetSha,WorkerProcessIdentity controller,string generationPath,DateOnly start,DateOnly end,decimal capital)
 {
  var targets=DailyFileReplayEnvironmentProfile.Require(binding);if(binding.RunId!=attempt.RunId||binding.Generation!=attempt.Generation||binding.RequestSha256!=attempt.SubmittedRequestSha256)throw new InvalidDataException("PREPARATION.ATTEMPT_MISMATCH");
  var normalSha=NormalRequestFingerprint(start,end,capital,sourceSha,presetSha);var targetSha=CanonicalJson.Hash(TargetEnvelope(binding));
  var input=new JsonObject{["OperationId"]=attempt.StartOperationId,["StartDate"]=start.ToString("yyyy-MM-dd"),["EndDateInclusive"]=end.ToString("yyyy-MM-dd"),["InitialCapitalUsd"]=capital,["SourceManifestSha256"]=sourceSha,["StrategyPresetSha256"]=presetSha};
  var run=new JsonObject{["Id"]=new JsonObject{["Value"]=attempt.RunId},["Revision"]=1,["Generation"]=attempt.Generation,["OperationId"]=attempt.StartOperationId,["RequestSha256"]=normalSha,["InfrastructureInstance"]=binding.InfrastructureInstance,["TargetRegistrySha256"]=targetSha,["Stage"]=2,["EvidenceSha256"]=targetSha,["Detail"]="Owned Version2 resource preparation; normal startup not yet admitted.",["LastCommandId"]=attempt.StartOperationId,["AcceptedAtUtc"]=attempt.AcceptedAtUtc,["UpdatedAtUtc"]=attempt.AcceptedAtUtc,["PredecessorFenceRequired"]=false,["PreviousRunId"]=null,["PreviousTargetSha256"]=""};
  var inputRoot=targets.InputDirectory;var protocol=Path.Combine(targets.MutableDirectory,"protocol");
  return new(){["Version"]=1,["Run"]=run,["Input"]=input,["FrozenOperationPath"]=Path.Combine(protocol,"normal-input-original.json"),["SourceManifestPath"]=Path.Combine(inputRoot,"source.json"),["StrategyPresetPath"]=Path.Combine(inputRoot,"preset.json"),["TargetManifestPath"]=Path.Combine(targets.MutableDirectory,"target.json"),["GenerationMetadataPath"]=generationPath,["MutableDirectory"]=targets.MutableDirectory,["ReadinessReceiptPath"]=Path.Combine(targets.MutableDirectory,"normal-readiness.json"),["CompletionReceiptPath"]=Path.Combine(targets.MutableDirectory,"normal-completion.json"),["StackOwnerToken"]=attempt.StartOperationId,["Controller"]=new JsonObject{["ProcessId"]=controller.ProcessId,["StartedUtcTicks"]=controller.ProcessStartedUtcTicks,["ExecutablePath"]=controller.ExecutablePath},["StackOwnerReceiptPath"]=Path.Combine(protocol,"version2-authority.json")};
 }
 static bool Hash(string s)=>s.Length==64&&s.All(char.IsAsciiHexDigitLower);
}



