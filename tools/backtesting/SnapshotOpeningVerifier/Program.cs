using System.Text.Json;
using System.Text.Json.Nodes;
using Ifm.SnapshotControllerProbe;
using Ifm.SnapshotOpeningVerifier;
using TomasAI.IFM.Application.Backtesting.CaseResources;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
if(args.Length!=3||args[0]!="--verify")throw new ArgumentException("--verify <immutable-verification-inputs.json> <new-result.json>");
if(File.Exists(args[2]))throw new IOException("New result path required");
var manifest=WorkerV2Files.ReadJson<OpeningVerificationManifest>(args[1],65536);
var pins=new[]{manifest.Case,manifest.IndependentOracle,manifest.BaselineObservation,manifest.FinalObservation,manifest.EffectAudit,manifest.WorkerExit,manifest.PhysicalObservations,manifest.ControllerEvidence,manifest.PreparedEnvelope,manifest.ProcessExit,manifest.Scenario};
foreach(var pin in pins){if(pin.Bytes is <1 or >33554432)throw new InvalidDataException("Verifier input bound");WorkerV2Files.Verify(pin);}
if(manifest.Schema!="IFM.SP10.OpeningVerificationInputs.v1"||manifest.IndependentOracle.Sha256!="0b461918355f78d807718617125b572ede91c9ad9be50fddfadf2e1bea21afef")throw new InvalidDataException("Independent SP02 oracle pin required");
var json=EsDailySnapshotJson.CreateOptions();T Read<T>(WorkerPinnedFile p)=>JsonSerializer.Deserialize<T>(WorkerV2Files.Read(p.Path,33554432),json)??throw new InvalidDataException("Null evidence");
JsonObject Object(WorkerPinnedFile p)=>JsonNode.Parse(WorkerV2Files.Read(p.Path,33554432))?.AsObject()??throw new InvalidDataException("Object evidence required");
var actualCase=Read<EsDailySnapshotCase>(manifest.Case);OpeningVerifier.RequireCaseIdentity(actualCase,manifest.Case.Sha256);
var report=OpeningVerifier.Verify(new(actualCase,Read<PrivateSnapshotObservationResult>(manifest.BaselineObservation),Read<PrivateSnapshotObservationResult>(manifest.FinalObservation),WorkerV2Files.ReadJson<CaseNonFinancialEffectProof>(manifest.EffectAudit.Path,65536),Object(manifest.WorkerExit),Object(manifest.PhysicalObservations),Object(manifest.ControllerEvidence),Object(manifest.ProcessExit),Object(manifest.Scenario),WorkerV2Files.Read(manifest.PreparedEnvelope.Path,1048576),Object(manifest.IndependentOracle)));
WorkerV2Files.WriteImmutable(args[2],new{Report=report,Inputs=manifest,StrategyEvaluated=false,FinancialLifecycleExecuted=false});return report.OpeningDecisionAccepted?0:2;
public sealed record OpeningVerificationManifest(string Schema,WorkerPinnedFile Case,WorkerPinnedFile IndependentOracle,WorkerPinnedFile BaselineObservation,WorkerPinnedFile FinalObservation,WorkerPinnedFile EffectAudit,WorkerPinnedFile WorkerExit,WorkerPinnedFile PhysicalObservations,WorkerPinnedFile ControllerEvidence,WorkerPinnedFile PreparedEnvelope,WorkerPinnedFile ProcessExit,WorkerPinnedFile Scenario);
