using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Control;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Composition;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Evaluation;
namespace Ifm.SnapshotRamQualificationRunner;
public static partial class Program
{
 // Explicit cold preparation for a newly selected binary. Market/history data and all economic
 // inputs stay unchanged; this is never called by startup, snapshot capture or Run.
 static int PrepareCurrentMorningBull(string payloadPath,string configurationPath,string outputDirectory)
 {
  if(Directory.Exists(outputDirectory))throw new InvalidOperationException("Fresh derived-input directory required.");
  var originalBytes=File.ReadAllBytes(payloadPath);
  var payload=JsonSerializer.Deserialize<BacktestingPreparedSessionPayload>(originalBytes,Json)!;
  var saved=JsonSerializer.Deserialize<BacktestingPreparedSavedConfiguration>(File.ReadAllBytes(configurationPath),Json)!;
  if(!saved.SelectedStrategies.SequenceEqual(["MorningBull"])||payload.ReplayRecords.Length!=13)
   throw new InvalidDataException("Exact controlled Morning Bull source required.");
  var implementation=typeof(EsDailySnapshotMarketPolicy).Assembly;
  var mvid=implementation.ManifestModule.ModuleVersionId;
  var implementationHash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(implementation.Location)));
  EsDailyCanonicalValue Bind(EsDailyCanonicalValue? value)=>value is EsDailyCanonicalValue.Map map?
   new EsDailyCanonicalValue.Map(map.Entries.Select(pair=>new KeyValuePair<string,EsDailyCanonicalValue>(pair.Key,
    pair.Key=="implementationMvid"?new EsDailyCanonicalValue.String(mvid.ToString("D")):
    pair.Key=="implementationSha256"?new EsDailyCanonicalValue.String(implementationHash):pair.Value)).ToImmutableArray()):
   throw new InvalidDataException("Explicit code-owned policy declaration required.");
  var derived=payload with{StrategyTemplates=payload.StrategyTemplates.Select(t=>t with{PolicyDeclarations=t.PolicyDeclarations! with{
   MarketCalculation=Bind(t.PolicyDeclarations!.MarketCalculation),
   ProtectionConstruction=EsDailyProtectionConstructionRecipeCodec.Seal(t.PolicyDeclarations.ProtectionConstruction! with{
    ImplementationMvid=mvid,ImplementationSha256=implementationHash,ContentHash=""},EsDailyProtectionConstructionRecipeCodec.Limits)}}).ToImmutableArray()};
  var bytes=JsonSerializer.SerializeToUtf8Bytes(derived,Json);
  var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
  saved=saved with{Sessions=[new(payload.SessionDate,hash,["MorningBull"])]};
  Directory.CreateDirectory(outputDirectory);
  File.WriteAllBytes(Path.Combine(outputDirectory,"prepared-session.json"),bytes);
  File.WriteAllBytes(Path.Combine(outputDirectory,"configuration.json"),JsonSerializer.SerializeToUtf8Bytes(saved,Json));
  File.WriteAllBytes(Path.Combine(outputDirectory,"current-code-preparation.json"),JsonSerializer.SerializeToUtf8Bytes(new{
   Contract="MorningBull.ExplicitCurrentCodePreparation.v1",OriginalPayloadPath=Path.GetFullPath(payloadPath),
   OriginalPayloadSha256=Convert.ToHexStringLower(SHA256.HashData(originalBytes)),DerivedPayloadSha256=hash,
   ImplementationMvid=mvid,ImplementationSha256=implementationHash,SourceRecordsUnchanged=true,
   HistoryAndIndicatorsUnchanged=true,EconomicPolicyInputsUnchanged=true,FinancialFactsAuthored=false},Json));
  Console.WriteLine("Prepared existing Morning Bull data against the selected implementation; no financial execution.");
  return 0;
 }
}
