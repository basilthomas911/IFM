using System.Text.Json.Nodes;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotMatrixVerifier;

/// <summary>Exact original/rebound boundary inputs; reviewed price corrections never relax boundary facts.</summary>
public static class MatrixBoundarySourceAdmission
{
 public const string OriginalSource="a9053c111e8954c8b39510d5afd455be57620e3889d971dbe6b7b92f02d6e51d";
 public const string ReboundSource="a3fbbf09ba2e3becc8b273e90ffc8d7b3483fb3599bbcc862c2f2213f7ca428c";
 // Independent review 8b7e7be6ac8d4a5306cf1624747f312f42296729d54824c0663b5fba4daa92e7;
 // exact immutable override 896f4f8787caa34181a20a05a5aa05dbb955b37d592238103a5bc0beb7003616.
 static readonly (string Case,string Original,string Revised)[] ReviewedPrices=
 [
  ("a6e471aa8e538457aae4e5b44fd15272c35a49ef037750c12e1efa612db72d81","1e3b785bec1e6760e97fa38cc50e38b8173d89f130f229bd966e990c0c6b8bbe","fdb3af01f4718899df24f27cebaaf8705271f2239c8b700e7879d907eb541da9"),
  ("5db08cdc2fc7651d6847ea65d8e85fc54fb5b66f2ae5c585090ad7b3eefbd428","ba44fb770771ebd4b766c2219d38ce149e2c7d8429a57d7dc733a316258f9127","ae5e7bc94a50c5bd8bead57d5b848c7eeb472b1c71ce5343d25abea73bd7a00d")
 ];
 public static bool ReviewedPrice(string caseSha,string originalSha,string revisedSha)=>ReviewedPrices.Any(r=>r.Case==caseSha&&r.Original==originalSha&&r.Revised==revisedSha);
 public static void Require(WorkerPinnedFile source,JsonObject receipt,WorkerPinnedFile @case,WorkerPinnedFile expected,WorkerPinnedFile oracle,WorkerPinnedFile coverage)
 {
  if(source.Sha256==OriginalSource){MatrixBoundaryVerifier.RequireSourcePins(receipt,[@case,expected,oracle,coverage]);return;}
  if(source.Sha256!=ReboundSource)throw new InvalidDataException("MATRIX.BOUNDARY.ORIGINAL_OR_QUALIFIED_REBOUND_SEAL_REQUIRED");
  var root=receipt["Root"]?.GetValue<string>()??throw new InvalidDataException("MATRIX.BOUNDARY.SOURCE_ROOT");
  var originalPath=WorkerV2Files.Within(root,Path.Combine(Path.GetDirectoryName(@case.Path)!,"expected.json"));
  var originalBytes=MatrixEvidenceReads.Read(new(originalPath,new FileInfo(originalPath).Length,WorkerV2Files.Hash(WorkerV2Files.Read(originalPath,134217728))),MatrixEvidenceRole.Evidence);
  var original=new WorkerPinnedFile(originalPath,originalBytes.Length,WorkerV2Files.Hash(originalBytes));
  MatrixBoundaryVerifier.RequireSourcePins(receipt,[@case,original,oracle,coverage]);
  if(expected.Sha256!=original.Sha256&&!ReviewedPrice(@case.Sha256,original.Sha256,expected.Sha256))throw new InvalidDataException("MATRIX.BOUNDARY.UNREVIEWED_EXPECTED_REVISION");
 }
}