using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ifm.SnapshotControllerProbe;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.SnapshotRuntime;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.SnapshotControllerProbe.UnitTests;
public sealed class ControllerEvidenceGuardTests
{
 [Theory][InlineData(1048576)][InlineData(4194304)]
 public void ControllerUsesExactDeclaredTransportInsteadOfHiddenDefault(int maximumBytes)
 {
  var profile=new SnapshotRuntimeProfileManifest(1,"",EsDailyProfile.SnapshotDecision,null!,"",null!,null!,null!,null!,TransportLimits:new(96,maximumBytes,1234,33554432));
  var actual=ControllerEvidenceGuards.DeclaredTransportLimits(profile);
  Assert.Equal(96,actual.MaxDepth);Assert.Equal(maximumBytes,actual.MaxBytes);Assert.Equal(1234,actual.MaxCollectionCount);
  Assert.Throws<InvalidDataException>(()=>ControllerEvidenceGuards.DeclaredTransportLimits(profile with{TransportLimits=null}));
 }
 static readonly string A=new('a',64), B=new('b',64);
 static PrivateSnapshotObservationResult Fresh()=>new(1,"case","Partial","owned_db","owned_runtime","actual-owned-marker",true,"RepeatableRead",true,false,false,true,false,false,A,A,A,4,0,0,[],[],[],["AuditNotYetWritten"],A);
 [Fact] public void EmptyAuditWithCompleteFinancialObservationAdmitsNextEffect()
 {
  var baseline=Fresh();var launched=false;
  ControllerEvidenceGuards.RequireFreshBaseline(baseline,"owned_db","owned_runtime");launched=true;
  Assert.True(launched);Assert.False(baseline.AuditSourceComplete);Assert.False(baseline.ReadModelsComplete);
 }
 [Theory][InlineData("timeout")][InlineData("unproved")][InlineData("financial")][InlineData("unknown")][InlineData("foreignDatabase")][InlineData("foreignOwner")][InlineData("missingMarker")]
 public void UnqualifiedBaselineRejectsBeforeWorkerLaunch(string fault)
 {
  var value=Fresh();value=fault switch{
   "timeout"=>value with{ObservedAllTables=false,NoFinancialMutation=false,Diagnostics=["PhysicalObservationTimeout"]},
   "unproved"=>value with{NoFinancialMutation=false},"financial"=>value with{HasFinancialEffects=true},
   "unknown"=>value with{HasUnclassifiedRows=true},"foreignDatabase"=>value with{Database="other"},
   "foreignOwner"=>value with{DatabaseOwner="other"},_=>value with{OwnershipMarker=null}};
  var launched=false;Assert.Throws<InvalidDataException>(()=>{ControllerEvidenceGuards.RequireFreshBaseline(value,"owned_db","owned_runtime");launched=true;});Assert.False(launched);
 }
 static JsonObject Physical()=>new(){["Version"]=1,["ProfileSha256"]=A,["PackageSha256"]=B,["Audit"]=new JsonObject{["UnjoinedAppends"]=0,["AppendUnconfirmed"]=0}};
 [Theory][InlineData("ProfileSha256")][InlineData("PackageSha256")][InlineData("Version")]
 public void WrongPhysicalIdentityRejectsBeforePreservation(string field)
 {
  var value=Physical();value[field]=field=="Version"?JsonValue.Create(2):JsonValue.Create("wrong");var preserved=false;
  Assert.Throws<InvalidDataException>(()=>{ControllerEvidenceGuards.RequirePhysicalIdentity(value,A,B);preserved=true;});Assert.False(preserved);
 }
 [Fact] public void ExactPhysicalIdentityAdmitsCounterInspection()=>ControllerEvidenceGuards.RequirePhysicalIdentity(Physical(),A,B);
 [Fact] public void ActualEffectSerializerMatchesStrictRetirementContract()
 {
  var proof=new CaseNonFinancialEffectProof(1,Guid.NewGuid(),2,A,B,A,false,false,0,0,B,B);
  var bytes=ControllerEvidenceGuards.SerializeOriginal("EffectAudit",proof);
  using var document=JsonDocument.Parse(bytes);Assert.True(document.RootElement.TryGetProperty("FinancialStateBeforeSha256",out _));Assert.False(document.RootElement.TryGetProperty("financialStateBeforeSha256",out _));
  var read=JsonSerializer.Deserialize<CaseNonFinancialEffectProof>(bytes,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow});Assert.Equal(proof,read);
 }
 [Theory][InlineData("StrategyAuditSource")][InlineData("StrategyReadModels")][InlineData("EffectAudit")][InlineData("WorkerFinalization")]
 public void PermittedMaterialRoleProducesPreservableBytes(string role)=>Assert.NotEmpty(ControllerEvidenceGuards.SerializeOriginal(role,new{Version=1}));
 [Theory][InlineData("WorkerPhysicalObservations")][InlineData("IndependentDatabaseObservation")][InlineData("IndependentDatabaseBaseline")][InlineData("FinancialJournal")]
 public void UnsupportedMaterialRoleRejectsBeforeWrite(string role)
 {
  var written=false;Assert.Throws<InvalidDataException>(()=>{var bytes=ControllerEvidenceGuards.SerializeOriginal(role,new{Version=1});written=bytes.Length>0;});Assert.False(written);
 }
 [Fact] public void AdministrativeCleanupCanProceedAfterCaseCancellation()
 {
  using var expiredCase=new CancellationTokenSource();expiredCase.Cancel();
  using var administration=ControllerEvidenceGuards.CreateAdministrativeCleanupScope(10);Assert.True(expiredCase.IsCancellationRequested);administration.Token.ThrowIfCancellationRequested();
  var cleanupEffectPerformed=false;administration.Token.ThrowIfCancellationRequested();cleanupEffectPerformed=true;Assert.True(cleanupEffectPerformed);
  administration.Cancel();Assert.Throws<OperationCanceledException>(()=>administration.Token.ThrowIfCancellationRequested());
 }
 [Theory][InlineData(0)][InlineData(-1)][InlineData(double.NaN)][InlineData(double.PositiveInfinity)]
 public void CleanupRequiresFiniteExplicitBudget(double seconds)=>Assert.Throws<ArgumentOutOfRangeException>(()=>ControllerEvidenceGuards.CreateAdministrativeCleanupScope(seconds));
 [Theory][InlineData("valid")][InlineData("wrongHash")][InlineData("wrongName")][InlineData("oversize")]
 public void PreparedOriginalRequiresExactBytesNameAndBound(string scenario)
 {
  var root=Path.Combine(Path.GetTempPath(),"ifm-original-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  var bytes=new byte[]{1,2,3,4};var hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
  var path=Path.Combine(root,scenario=="wrongName"?"prepared-invalid.risk-v1":"prepared-"+(scenario=="wrongHash"?A:hash)+".risk-v1");File.WriteAllBytes(path,bytes);
  try{
   if(scenario=="valid")Assert.Equal(bytes,ControllerEvidenceGuards.ReadPreparedOriginal(path,4));
   else Assert.ThrowsAny<Exception>(()=>ControllerEvidenceGuards.ReadPreparedOriginal(path,scenario=="oversize"?3:4));
  }finally{File.Delete(path);Directory.Delete(root);}
 }
}
