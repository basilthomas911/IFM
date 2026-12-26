using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.CaseControl;
using TomasAI.IFM.Application.Backtesting.CaseControl.Hosting;
using TomasAI.IFM.Application.Backtesting.CaseControl.Persistence;
using TomasAI.IFM.Application.Backtesting.CaseControl.WorkerBridge;
using TomasAI.IFM.Application.Backtesting.CaseContracts;
using TomasAI.IFM.Application.Backtesting.CaseCoverage;
namespace TomasAI.IFM.Application.Backtesting.CasePreparation;
public sealed record OwnedNormalCaseSelection(ControlCaseCatalogEntry Catalog,string PackageRoot,string CaseRelativePath,string? ContentStoreRoot,CoverageQualificationOptions Qualification);
/// <summary>Loads only backend-selected source bytes after durable request lookup. Genuine qualification is cached for this host lifetime, never reconstructed from a caller's JSON claim.</summary>
public sealed class OwnedNormalCaseCatalog : IDisposable
{
 readonly IReadOnlyDictionary<string,OwnedNormalCaseSelection> selections;
 readonly Dictionary<string,OwnedNormalCaseSnapshot> accepted=new(StringComparer.Ordinal);
 readonly SemaphoreSlim serial=new(1,1);
 public OwnedNormalCaseCatalog(IReadOnlyList<OwnedNormalCaseSelection> selections)
 {
  if(selections.Count is <1 or >128)throw new ArgumentException("Bounded selected case catalog required.");
  this.selections=selections.ToDictionary(x=>x.Catalog.CaseSha256,StringComparer.Ordinal);
  foreach(var s in selections){if(!Path.IsPathFullyQualified(s.PackageRoot)||s.ContentStoreRoot is not null&&!Path.IsPathFullyQualified(s.ContentStoreRoot)||Path.IsPathRooted(s.CaseRelativePath)||s.CaseRelativePath.Split('/','\\').Any(x=>x is ".." or "."))throw new ArgumentException("Explicit backend-selected bounded portable package locations required.");}
 }
 public async Task<OwnedNormalCaseSnapshot> GetAsync(ControlAttempt attempt,CancellationToken token)
 {
  var sha=attempt.SubmittedInputs["caseSha256"]?.GetValue<string>();if(sha is null||!selections.TryGetValue(sha,out var s)||s.Catalog.QualifiedResolved.Sha256!=attempt.ResolvedCaseSha256)throw new InvalidDataException("PREPARATION.CASE_NOT_SELECTED");
  await serial.WaitAsync(token);try
  {
   if(accepted.TryGetValue(sha,out var prior))return prior;
   var package=await new PortableCasePackageLoader(new(MaximumTotalBytes:2000000000,MaximumArtifacts:512)).LoadAsync(s.PackageRoot,s.CaseRelativePath,s.ContentStoreRoot,token);
   try
   {
    var resolved=new CasePackageResolver().Resolve(package);if(package.RootSha256!=sha||resolved.Sha256!=s.Catalog.SchemaResolved.Sha256)throw new InvalidDataException("PREPARATION.CASE_BYTES_CHANGED");
    var receipt=await new PortableSourceCoverageQualifier().QualifyAsync(package,resolved,s.Qualification,token);
    var original=await WorkerBridgeFiles.ReadAsync(s.Catalog.CoverageReceipt.Path,token);if(WorkerBridgeFiles.Hash(original)!=s.Catalog.CoverageReceipt.Sha256||!receipt.CoverageValidated||CanonicalJson.Hash(receipt.ReadDocument())!=CanonicalJson.Hash(StrictControlJson.Parse(original)))throw new InvalidDataException("PREPARATION.ACTUAL_COVERAGE_CHANGED");
    var snapshot=new OwnedNormalCaseSnapshot(package,resolved,receipt);accepted.Add(sha,snapshot);return snapshot;
   }catch{package.Dispose();throw;}
  }finally{serial.Release();}
 }
 public void Dispose(){foreach(var row in accepted.Values)row.Package.Dispose();serial.Dispose();}
}
