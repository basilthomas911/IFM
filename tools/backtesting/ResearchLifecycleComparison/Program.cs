using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.ResearchLifecycleComparison;
public sealed record ResearchParityFilePin(string Path,long Bytes,string Sha256);
public sealed record ResearchComparisonInput(int Version,string Contract,ResearchParityFilePin Reference,ResearchParityFilePin Actual,ResearchParityFilePin OrdinalMappings,ResearchParityFilePin QualificationArtifact,ResearchComparisonQualification Qualification,ResearchComparisonCoverage Coverage,ResearchParityFilePin HealthArtifact,ResearchParityFilePin? Tolerances=null);
public static class Program
{
 static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
 static byte[] Read(ResearchParityFilePin p,long max=134217728){if(p.Bytes<1||p.Bytes>max||!Path.IsPathFullyQualified(p.Path)||p.Sha256.Length!=64||!p.Sha256.All(char.IsAsciiHexDigitLower))throw new InvalidDataException("RESEARCH.PARITY.EXACT_BOUNDED_PIN_REQUIRED");WorkerV2Files.RequireSafePath(p.Path);using var f=new FileStream(p.Path,FileMode.Open,FileAccess.Read,FileShare.Read);if(f.Length!=p.Bytes)throw new InvalidDataException("RESEARCH.PARITY.PIN_SIZE");var b=new byte[checked((int)p.Bytes)];f.ReadExactly(b);if(Convert.ToHexStringLower(SHA256.HashData(b))!=p.Sha256)throw new InvalidDataException("RESEARCH.PARITY.PIN_HASH");WorkerV2Files.RejectDuplicateProperties(b);return b;}
 static T Load<T>(ResearchParityFilePin p)=>JsonSerializer.Deserialize<T>(Read(p),Json)??throw new InvalidDataException("RESEARCH.PARITY.NULL");
 public static int Main(string[] args)
 {
  if(args.Length!=3)throw new ArgumentException("<comparison-manifest.json> <sha256> <NEW-report.json>");var info=new FileInfo(Path.GetFullPath(args[0]));var manifest=new ResearchParityFilePin(info.FullName,info.Length,args[1]);var input=JsonSerializer.Deserialize<ResearchComparisonInput>(Read(manifest,1048576),Json)!;
  if(input.Version!=1||input.Contract!="ResearchLifecycleComparisonInput.v1"||input.QualificationArtifact.Sha256!=input.Qualification.QualificationReceiptSha256)throw new InvalidDataException("RESEARCH.PARITY.INDEPENDENT_QUALIFICATION_ARTIFACT_REQUIRED");Read(input.QualificationArtifact);
  var expected=Load<ResearchLegacyTradeTrace[]>(input.Reference);var actual=Load<ResearchActualTradeTrace[]>(input.Actual);var mappings=Load<ResearchOrdinalMapping[]>(input.OrdinalMappings);var tolerances=input.Tolerances is{} t?Load<ResearchPinnedTolerance[]>(t):[];if(expected.Length>10000||actual.Length>10000||mappings.Length>10000)throw new InvalidDataException("RESEARCH.PARITY.TRADE_COUNT_BOUND");
  var result=HistoricalTradeLifecycleComparison.Compare(expected,actual,mappings,input.Qualification,tolerances,input.Coverage,Load<ResearchActualCorpusHealth>(input.HealthArtifact));using var output=new FileStream(Path.GetFullPath(args[2]),FileMode.CreateNew,FileAccess.Write,FileShare.None);JsonSerializer.Serialize(output,new{Manifest=manifest,Inputs=input,Result=result,OriginalReferencesOverwritten=false,FinancialPortsAvailable=false,WorkflowInvoked=false},Json);
  return result.ObservableResearchParity is ResearchComparisonVerdict.ExactMatch or ResearchComparisonVerdict.WithinPinnedNumericalTolerance?0:2;
 }
}
