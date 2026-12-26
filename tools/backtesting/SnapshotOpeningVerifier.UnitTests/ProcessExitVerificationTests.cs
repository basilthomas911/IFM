using System.Text.Json.Nodes;
using Ifm.SnapshotOpeningVerifier;
namespace Ifm.SnapshotOpeningVerifier.UnitTests;
public sealed class ProcessExitVerificationTests
{
 static JsonObject Reply()=>new(){["RunId"]="run",["Generation"]=1L,["WorkerToken"]="token",["ProfileSha256"]="profile",["PackageSha256"]="package"};
 static JsonObject Exit(){var r=Reply();r["Version"]=1;r["Contract"]="SnapshotObservedProcessExit.v1";r["EvidenceKind"]="AuthenticatedRetainedOsProcessHandle";r["ExitCode"]=0;r["Worker"]=new JsonObject{["ProcessId"]=123,["ProcessStartedUtcTicks"]=1000L};r["Observer"]=new JsonObject{["ProcessId"]=456};r["ObservingControllerEpoch"]=1L;return r;}
 static List<string> Check(JsonObject value){var f=new List<string>();OpeningVerifier.VerifyProcessExit(value,Reply(),(pass,code)=>{if(!pass)f.Add(code);});return f;}
 [Fact] public void ActualRetainedHandleZeroExitMatchesIndependentWorkerReply()=>Assert.Empty(Check(Exit()));
 [Theory][InlineData("ExitCode")][InlineData("RunId")][InlineData("Generation")][InlineData("WorkerToken")][InlineData("ProfileSha256")][InlineData("PackageSha256")][InlineData("EvidenceKind")][InlineData("Worker")]
 public void NonzeroOrForeignOrMissingActualExitCannotPass(string field){var r=Exit();r[field]=field switch{"ExitCode"=>JsonValue.Create(2),"Generation"=>JsonValue.Create(2L),"Worker"=>null,_=>JsonValue.Create("foreign")};Assert.NotEmpty(Check(r));}
}
