using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.Control;
namespace Ifm.SnapshotNativeMappingProbe;
public static class NativeMappingFilePreparation
{
 public static Task WriteAsync(Ifm.SnapshotNativeFeedOwner.NativeFeedOwnedRequest request,CancellationToken token)
  =>BacktestingControlEvidence.WriteOrVerifyAsync(Path.Combine(request.MutableDirectory,"source-file-actuator-preflight.json"),JsonSerializer.SerializeToUtf8Bytes(new{Schema="IFM.SP16.NativeSourceFileActuatorPreflight.v1",request.RunId,request.Generation,NativeStarted=false}),token);
 public static async Task<string> RunComponentAsync(string invocation,string expectedHash,bool omitProvision)
 {
  var bytes=File.ReadAllBytes(invocation);if(bytes.Length>1048576||Convert.ToHexStringLower(SHA256.HashData(bytes))!=expectedHash)throw new InvalidDataException("MAPPING.FILE_PREFLIGHT_INVOCATION_PIN");
  var packet=JsonSerializer.Deserialize<NativeMappingInvocation>(bytes)!;var r=packet.Request;var root=Path.GetDirectoryName(Path.GetFullPath(invocation))!;
  if(Path.GetFullPath(r.MutableDirectory)!=Path.Combine(root,"owned-mutable"))throw new InvalidDataException("MAPPING.FILE_PREFLIGHT_EXACT_OWNED_ROOT");
  var dummyAdmission=new TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2.WorkerPinnedFile(invocation,bytes.Length,expectedHash);var policy=NativeMappingAccess.Policy(r,dummyAdmission);
  if(omitProvision)policy=policy with{Rules=policy.Rules.Where(x=>!(x.Capability=="owned-file"&&x.Mode=="provision")).ToArray()};
  using var access=new CaseAccessSession(policy,()=>{});NormalEffectAccess.Install(access);AppContext.SetSwitch("IFM.Harness.RequireEffectAudit",true);
  Exception? primary=null;var read=NormalEffectAccess.OpenPinnedRead("native-process",r.Executable.Path);
  try{await WriteAsync(r,default);}
  catch(Exception error){primary=error;}
  finally{BacktestingPrimaryFailureLease.Dispose(read,primary);}
  if(omitProvision){if(primary is not CaseAccessException{Code:"ACCESS.UNDECLARED"}||!primary.Data.Contains("BACKTEST.CONSTRUCTOR.READ_LEASE_CLEANUP"))throw new InvalidDataException("MAPPING.EXPECTED_ORIGINAL_AND_CLEANUP_NOT_RETAINED");}
  else if(primary is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();
  return JsonSerializer.Serialize(new{Schema="IFM.SP16.NativeFileActuatorComponent.v1",Accepted=true,Mode=omitProvision?"MissingProvisionNegative":"ActualNormalEvidencePositive",OriginalCode=(primary as CaseAccessException)?.Code,Cleanup=primary?.Data["BACKTEST.CONSTRUCTOR.READ_LEASE_CLEANUP"],NativeStarted=false,DatabaseAccessed=false,StrategyEvaluated=false,Access=access.Snapshot()});
 }
}
