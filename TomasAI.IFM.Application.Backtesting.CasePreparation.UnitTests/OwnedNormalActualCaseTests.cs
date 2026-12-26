using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.CasePreparation;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
public class OwnedNormalActualCaseTests
{
 sealed class ActualFact:FactAttribute{public ActualFact(){if(Environment.GetEnvironmentVariable("IFM_TEST_OWNED_CASE_CATALOG")!="1")Skip="Requires explicit retained real portable case and frozen offline decoder; no services/application.";}}
 [ActualFact]public async Task ActualSourceQualificationMatchesTrustedOriginalAndSecondLookupReusesSameImmutableSnapshot()
 {
  var root=Environment.GetEnvironmentVariable("IFM_TEST_REPO_ROOT")??throw new InvalidOperationException("Explicit test repo root required");
  var config=StrictControlJson.Parse(File.ReadAllBytes(Path.Combine(root,".artifacts/w03/evidence/control-host-inspection-config-v1.json")));
  var row=config["Cases"]![0]!.Deserialize<ControlCaseCatalogEntry>()!;
  var decoder=Path.Combine(root,".artifacts/w02-source-decode-target/debug/ifm-offline-source-decode.exe");
  var scratch=Path.Combine(root,".artifacts/w04/private/owned-case-catalog-"+Guid.NewGuid().ToString("N"));
  using var catalog=new OwnedNormalCaseCatalog([new(row,Path.Combine(root,".artifacts/w02-contracts/morning-bull-profit-v3"),"case.json",Path.Combine(root,".artifacts/w02-contracts/content"),new(decoder,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(decoder))),TimeSpan.FromMinutes(10),scratch))]);
  var now=DateTimeOffset.Parse("2026-11-04T14:25:00.1Z");var a=new ControlAttempt(Guid.NewGuid(),1,Guid.NewGuid(),new('a',64),row.QualifiedResolved.Sha256,new('b',64),1,1,ControlPhase.Preparing,ControlOutcome.None,ControlReconciliation.NotRequired,ControlWorkerState.NotCreated,ControlEvidenceState.Pending,now,now,now.AddMinutes(10),new(){["schemaVersion"]=2,["caseSha256"]=row.CaseSha256});
  var first=await catalog.GetAsync(a,CancellationToken.None);Assert.True(first.Coverage.CoverageValidated);Assert.Equal(27,first.Coverage.ReadDocument()["gates"]!.AsArray().Count);
  var second=await catalog.GetAsync(a,CancellationToken.None);Assert.Same(first,second);
  var evidence=new{Version=1,CaseSha256=first.Package.RootSha256,SchemaResolvedSha256=first.Resolved.Sha256,TrustedCoverageSha256=row.CoverageReceipt.Sha256,ActualCoverageCanonicalSha256=TomasAI.IFM.Application.Backtesting.CaseContracts.CanonicalJson.Hash(first.Coverage.ReadDocument()),GateCount=first.Coverage.ReadDocument()["gates"]!.AsArray().Count,SecondLookupReusedSameSnapshot=ReferenceEquals(first,second),ApplicationStarted=false,ServicesStarted=false,TradingAuthorized=false};
  await File.WriteAllTextAsync(Path.Combine(root,".artifacts/w04/evidence/owned-normal-actual-case-catalog-v1.json"),JsonSerializer.Serialize(evidence,new JsonSerializerOptions{WriteIndented=true}));
 }
}
