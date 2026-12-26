using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ifm.InMemoryCSharp;
using Ifm.ResearchNormalPreparation;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;

var root=Path.GetFullPath(args[0]);var fixture=Path.Combine(root,"fixture");
var json=EsDailySnapshotJson.CreateOptions();var limits=new EsDailyCanonicalLimits(128,4194304,100000);
var basis=JsonSerializer.Deserialize<EsDailySnapshotCase>(File.ReadAllBytes(Path.Combine(root,"provisional-case.json")),json)!;
var supplied=basis.Snapshots.Select(s=>{
 var i=s.Identity;i=i with{EvaluationId=EsDailyCanonicalIdentity.EvaluationId(i.Namespace,i.EvaluationScopeId,i.OriginalTriggerId,i.StrategyCode.ToString(),limits),SnapshotId=EsDailyCanonicalIdentity.SnapshotId(i.Namespace,i.EvaluationScopeId,i.OriginalTriggerId,i.StrategyCode.ToString(),limits),GroupId=EsDailyCanonicalIdentity.GroupId(i.Namespace,i.EvaluationScopeId,i.OriginalTriggerId,limits)};
 var value=s with{Identity=i,SnapshotHash=null};return value with{SnapshotHash=EsDailySnapshotWire.Hash(value,limits)};
}).ToImmutableArray();
var staged=Seal(basis,supplied);Write(Path.Combine(fixture,"case.json"),staged);Write(Path.Combine(fixture,"clock.json"),staged.Clock);Write(Path.Combine(fixture,"effect-policy.json"),staged.EffectPolicy);
File.Copy(Path.Combine(fixture,"case.json"),Path.Combine(fixture,"sources/author-context.case.json"),false);
var context=LoadContext(fixture);var plain=new PreparedWave(context);
var seedPath=Path.Combine(fixture,"sources","author-seed-publications.json");var seed=PreparedPublicationDataset.Author(plain,seedPath);var dataset=PreparedPublicationDataset.Load(seed,context);
var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};options.Converters.Add(new JsonStringEnumConverter());
var recipe=JsonSerializer.Deserialize<ResearchPreparationRecipe>(File.ReadAllBytes(Path.Combine(root,"preparation-recipe.json")),options)!;
var fundingPath=Path.Combine(args[1],"tools/backtesting/recipes/es-daily/funding/v1/minimum25000-required50000.candidate.json");var fundingBytes=File.ReadAllBytes(fundingPath);using var fundingDoc=JsonDocument.Parse(fundingBytes);var funding=EsDailyFundingRecipeContract.Bind(fundingBytes,Hash(fundingBytes),fundingDoc.RootElement.GetProperty("publicationReference").GetString()!,limits);
var id=new Guid(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("ShortFixtureAuthor/"+context.SourceSha256)).AsSpan(0,16));
var frozen=DateTime.UnixEpoch.AddTicks(plain.OpeningNs/100).AddSeconds(-1);var end=DateTime.UnixEpoch.AddTicks(plain.Source[^1].ReceiveNs/100+1);
var policies=await PreparedPolicyProjection.CreateFromRecipeAsync(context.OpeningSnapshots,recipe,funding,frozen,end,id,limits);
var wave=new PreparedWave(context,dataset,policies.Bindings);
var result=await new WaveRunner().RunAsync(wave,id);
if(result.ExecutionOutcome=="EvaluationError"||result.Snapshots.Length<4||result.Decisions.Length!=result.Snapshots.Length*5)throw new InvalidDataException("SHORT.AUTHOR.NORMAL_SOURCE_COVERAGE_REQUIRED");
var opening=result.Snapshots.Take(4).Select(AlignControlledCalculation).ToImmutableArray();if(opening.Select(s=>s.Identity.StrategyCode).Distinct().Count()!=4)throw new InvalidDataException("SHORT.AUTHOR.FOUR_TARGETS_REQUIRED");
var final=Seal(staged,opening);final=final with{FreshState=final.FreshState with{Namespace=opening[0].Identity.Namespace}};final=final with{ContentHash=""};final=CaseHash(final);
foreach(var s in opening){var item=final.OperatorConfigurationPreparation.Single(m=>m.Id==s.Identity.StrategyCode.ToString());Write(Path.Combine(fixture,item.Locator!),s.Configuration.Value!);}
var cfg=final.OperatorConfigurationPreparation.Select(Rehash).ToImmutableArray();var prototype=final.CausalSourceManifests[0];
var refs=final.CausalSourceManifests.Add(prototype with{Kind="SyntheticControlledNormalCaptureContext.v1",Id="IM.Short.AuthorContext",ContentSha256=Hash(File.ReadAllBytes(Path.Combine(fixture,"sources/author-context.case.json"))),Locator="sources/author-context.case.json"}).Add(prototype with{Kind="SyntheticControlledNormalCapturePublications.v1",Id="IM.Short.AuthorSeedPublications",ContentSha256=Hash(File.ReadAllBytes(seedPath)),Locator="sources/author-seed-publications.json"});
final=final with{OperatorConfigurationPreparation=cfg,CausalSourceManifests=refs,FreshState=final.FreshState with{ReusableImmutablePreparation=refs.AddRange(cfg)},ContentHash=""};final=CaseHash(final);
Write(Path.Combine(fixture,"case.json"),final);Write(Path.Combine(fixture,"clock.json"),final.Clock);Write(Path.Combine(fixture,"effect-policy.json"),final.EffectPolicy);
var finalContext=LoadContext(fixture);var finalWave=new PreparedWave(finalContext);var finalPublications=PreparedPublicationDataset.Author(finalWave,Path.Combine(root,"market-publications.json"));
Write(Path.Combine(root,"normal-opening-capture.json"),new{Schema="IM.Short.NormalOpeningCapture.v1",CaseId=final.CaseId,RunId=id,SourceSha256=context.SourceSha256,SourceRows=result.SourceRows,result.ItiTriggers,result.PriceMilestoneTriggers,Snapshots=opening,Decisions=result.Decisions.Take(20).ToImmutableArray(),result.ExecutionOutcome,FinancialExecutionEnabled=false,ExpectedOracleRead=false,NormalPolicyProducer=policies.Producer});
Write(Path.Combine(root,"case-authoring-receipt.json"),new{Schema="IM.Short.CanonicalCaseAuthoring.v1",Case=Pin(Path.Combine(fixture,"case.json")),MarketPublications=finalPublications,SourceRows=result.SourceRows,PrefixRows=3,OpeningRawOrdinal=4,SourceHash=context.SourceSha256,ActualNormalCapture=true,SnapshotCount=opening.Length,AllFiveOperatorRows=result.Decisions.Length,FinancialExecutionEnabled=false,ExpectedOracleRead=false,OriginalFixturesChanged=false,DevelopmentStarted=false});
Console.WriteLine(JsonSerializer.Serialize(new{Case=Pin(Path.Combine(fixture,"case.json")),MarketPublications=finalPublications,result.SourceRows,result.ItiTriggers,result.PriceMilestoneTriggers,OpeningTargets=opening.Length,FinancialExecution=false}));

EsDailyStrategySnapshot AlignControlledCalculation(EsDailyStrategySnapshot snapshot)
{
 var key=EsDailyCapturedRiskAuthorityCodec.ExtensionKey;
 if(!snapshot.Extensions.TryGetValue(key,out var value))return snapshot;
 var model=EsDailyCapturedRiskAuthorityCodec.Read(value);
 if(model.ProvenanceKind!="SyntheticControlled")return snapshot;
 if(model.Contract!=snapshot.InstrumentSession.Value?.Contract.Value)throw new InvalidDataException("SHORT.AUTHOR.CONTROLLED_CALCULATION_CONTRACT_REQUIRED");
 // This is a declared synthetic calculation, not an owning financial export.
 // Preserve all amounts, evidence, receipts and times; bind only its identity
 // to the actual normal capture before the financial materializer consumes it.
 var aligned=model with{Namespace=snapshot.Identity.Namespace,EvaluationScopeId=snapshot.Identity.EvaluationScopeId};
 var next=snapshot with{Extensions=snapshot.Extensions.SetItem(key,EsDailyCapturedRiskAuthorityCodec.Write(aligned)),SnapshotHash=null};
 return next with{SnapshotHash=EsDailySnapshotWire.Hash(next,limits)};
}

EsDailySnapshotCase Seal(EsDailySnapshotCase c,ImmutableArray<EsDailyStrategySnapshot> snapshots)
{
 var next=c with{Snapshots=snapshots,CausalSourceManifests=c.CausalSourceManifests.Select(Rehash).ToImmutableArray(),Scenario=c.Scenario.Select(i=>i.Kind=="EvaluateSnapshotGroup"?i with{Input=new EsDailyCanonicalValue.String(snapshots[0].Identity.GroupId)}:i).ToImmutableArray(),ContentHash=""};return CaseHash(next);
}
EsDailyManifestReference Rehash(EsDailyManifestReference m)=>m.Locator is{} path?m with{ContentSha256=Hash(File.ReadAllBytes(Path.Combine(fixture,path)))}:m;
EsDailySnapshotCase CaseHash(EsDailySnapshotCase c)=>c with{ContentHash=EsDailyCanonical.Hash(EsDailyCanonical.FromJson(JsonSerializer.SerializeToElement(c,json),true),new(128,33554432,100000))};
PreparedContext<EsDailyStrategySnapshot> LoadContext(string p)=>PreparedContextLoader.Load(PinInput(Path.Combine(p,"case.json"),4194304),PinInput(Path.Combine(p,"sources","complete-future-tape.json"),8388608),new Dictionary<string,InputPin>{{"Raw.DBN",PinInput(Path.Combine(p,"sources","source.dbn"),1048576)},{"calibration.json",PinInput(Path.Combine(p,"sources","calibration.json"),1048576)}},e=>e.Deserialize<EsDailyStrategySnapshot>(json)!);
InputPin PinInput(string p,long max)=>new(p,Hash(File.ReadAllBytes(p)),max);
object Pin(string p)=>new{Path=p,Bytes=new FileInfo(p).Length,Sha256=Hash(File.ReadAllBytes(p))};
string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
void Write(string p,object v)=>File.WriteAllBytes(p,JsonSerializer.SerializeToUtf8Bytes(v,json));
