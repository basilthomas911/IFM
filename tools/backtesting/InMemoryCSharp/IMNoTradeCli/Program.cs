using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ifm.InMemoryCSharp;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

// Build/fixture authoring never calls this executable. Caller must first qualify IM04 and IM05.
if(args.Length!=4||args[0]!="--execute-after-im05")
    throw new ArgumentException("Expected --execute-after-im05 <manifest.json> <manifest-sha256> <new-output-directory> after IM04/IM05 qualification.");
var started=Stopwatch.GetTimestamp();
using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(120));
var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=128};
var manifest=JsonSerializer.Deserialize<Invocation>(Read(new(args[1],args[2],16384)),options)??throw new InvalidDataException("IM06.MANIFEST_REQUIRED");
if(manifest.Schema!="IFM.InMemoryCSharp.NoTradeInvocation.v1"||manifest.FinancialExecutionAllowed||manifest.LiveBrokerAllowed)
    throw new InvalidDataException("IM06.NONFINANCIAL_MANIFEST_REQUIRED");
var output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))throw new IOException("IM06.NEW_OUTPUT_REQUIRED");
Directory.CreateDirectory(output);
var runId=Guid.NewGuid();var limits=new EsDailyCanonicalLimits(128,4194304,100000);
var fixture=NoTradeFixture.Load(manifest.Fixture);
using var basis=JsonDocument.Parse(Read(manifest.ConfigurationBasis));
var snapshots=basis.RootElement.GetProperty("snapshots").EnumerateArray().Select(e=>JsonSerializer.Deserialize<EsDailyStrategySnapshot>(e,EsDailySnapshotJson.CreateOptions())??throw new InvalidDataException("IM06.CONFIGURATION_BASIS_REQUIRED")).ToImmutableArray();
var recipe=JsonSerializer.Deserialize<ResearchPreparationRecipe>(Read(manifest.PreparationRecipe),options)??throw new InvalidDataException("IM06.RECIPE_REQUIRED");
var fundingBytes=Read(manifest.FundingRecipe);using var fundingDocument=JsonDocument.Parse(fundingBytes);
var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,manifest.FundingRecipe.Sha256,fundingDocument.RootElement.GetProperty("publicationReference").GetString()!,limits);
using var oracle=JsonDocument.Parse(Read(manifest.Oracle));
if(oracle.RootElement.GetProperty("schema").GetString()!="IFM.InMemoryCSharp.NoTradeOracle.v1"||oracle.RootElement.GetProperty("caseId").GetString()!=fixture.Input.CaseId||oracle.RootElement.GetProperty("fixture").GetProperty("sha256").GetString()!=fixture.Sha256)
    throw new InvalidDataException("IM06.INDEPENDENT_ORACLE_SCOPE");
var policies=await PreparedPolicyProjection.CreateFromRecipeAsync(snapshots,recipe,funding,fixture.Input.PreparationAvailableUtc,fixture.Input.RthEndUtc,runId,limits,deadline.Token);
var result=await NoTradeRunner.RunAsync(fixture,policies.Targets,runId,limits,deadline.Token);
var mismatches=new List<string>();
foreach(var decision in result.Decisions)
{
    var expected=oracle.RootElement.GetProperty("expected").GetProperty(decision.Identity.StrategyCode.ToString()).GetProperty(decision.Operator.ToString());
    if(expected.GetProperty("executionStatus").GetString()!=decision.ExecutionStatus.ToString()||expected.GetProperty("businessDecision").GetString()!=decision.BusinessDecision.ToString()||expected.GetProperty("reasonCode").GetString()!=decision.ReasonCode)
        mismatches.Add($"{decision.Identity.StrategyCode}/{decision.Operator}: {decision.ExecutionStatus}/{decision.BusinessDecision}/{decision.ReasonCode}");
}
if(result.Snapshots.Length!=oracle.RootElement.GetProperty("snapshotCount").GetInt32()||result.Decisions.Length!=oracle.RootElement.GetProperty("decisionCount").GetInt32()||result.FinancialHandoffRoutes!=0||result.FinancialSubmissionAttempts!=0||result.ExposureMutationRoutes!=0||!result.AccountUnchangedByCapabilityAbsence||result.FinancialExecutionAllowed||result.LiveBrokerAllowed)
    mismatches.Add("IM06.COVERAGE_OR_CAPABILITY_ABSENCE_MISMATCH");
var elapsed=Stopwatch.GetElapsedTime(started);if(elapsed>=TimeSpan.FromSeconds(120))mismatches.Add("IM06.PHYSICAL_120_SECOND_LIMIT");
var wire=EsDailySnapshotJson.CreateOptions();wire.WriteIndented=true;
Write("result.json",result,wire);
Write("verdict.json",new{Schema="IFM.InMemoryCSharp.NoTradeVerdict.v1",RunId=runId,Executed=true,Accepted=mismatches.Count==0,Mismatches=mismatches,PhysicalMilliseconds=elapsed.TotalMilliseconds,ManifestSha256=args[2],FixtureSha256=fixture.Sha256,OracleSha256=manifest.Oracle.Sha256,PolicyProducer=policies.Producer,FinancialExecutionAllowed=false,LiveBrokerAllowed=false,FinancialEvidenceScope=result.FinancialEvidenceScope},options);
Console.WriteLine($"IM06 completed: accepted={mismatches.Count==0}; snapshots={result.Snapshots.Length}; decisions={result.Decisions.Length}; physicalMs={elapsed.TotalMilliseconds:F1}");
return mismatches.Count==0?0:1;

byte[] Read(InputPin pin)
{
    if(pin.MaximumBytes is <1 or >4194304||pin.Sha256.Length!=64)throw new InvalidDataException("IM06.INPUT_BOUND_REQUIRED");
    using var file=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
    if(file.Length<1||file.Length>pin.MaximumBytes)throw new InvalidDataException("IM06.INPUT_BOUND");
    var bytes=new byte[checked((int)file.Length)];file.ReadExactly(bytes);
    if(file.ReadByte()!=-1||Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("IM06.INPUT_PIN");
    return bytes;
}
void Write<T>(string name,T value,JsonSerializerOptions serializer)
{using var file=new FileStream(Path.Combine(output,name),FileMode.CreateNew,FileAccess.Write,FileShare.Read);JsonSerializer.Serialize(file,value,serializer);file.Flush(true);}
sealed record Invocation(string Schema,InputPin Fixture,InputPin Oracle,InputPin ConfigurationBasis,InputPin PreparationRecipe,InputPin FundingRecipe,bool FinancialExecutionAllowed,bool LiveBrokerAllowed);
