using System.Collections.Immutable;
using Ifm.ResearchCausalSnapshots;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.Research.Runner;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

public sealed record ResearchSourceUnavailableProof(string DecisionId,string SnapshotHash,EsDailyIdentity Identity,string RawDecisionSha256,string RawSourceSha256,long BarEndNs,long PublishedNs,long KnowledgeCutNs,long SourceOrdinal,ImmutableArray<string> AbsentEmaSeeds,bool CapturedValid,bool CapturedWarm,EsDailySourceReceipt EmaReceipt,EsDailySourceReceipt AtrReceipt);
public sealed record ResearchSourceReadinessReport(string Contract,ResearchPinnedInput Profile,long ExpectedSourceUnavailableRecords,long RawTechnicalStops,long UnexpectedTechnicalStops,long MissingDecisions,bool FinancialEffectsObserved,bool ExecutionQualified,ImmutableArray<ResearchSourceUnavailableProof> Records);

/// <summary>Research evidence qualification only. Does not modify a workflow result or its raw health.</summary>
public sealed class ResearchSourceReadinessQualification(ResearchPinnedInput profile,string rawSourceSha256)
{
 public const string Version="ResearchColdSourceReadinessQualification.v1";
 public const string ReviewedProfileSha256="11806694379e8e993198eedd23be505feb5215a6cca162799401c432a02abc1a";
 readonly List<ResearchSourceUnavailableProof> proofs=[];
 readonly HashSet<string> recorded=[];
 public long ExpectedSourceUnavailableRecords=>proofs.Count;
 static readonly JsonSerializerOptions Wire=EsDailySnapshotJson.CreateOptions();
 public static void ValidateProfile(ResearchPinnedInput pin)
 {
  if(pin.Sha256!=ReviewedProfileSha256)throw new InvalidDataException("RESEARCH.READINESS.UNREVIEWED_PROFILE");
  using var document=JsonDocument.Parse(ResearchCorpusScope.ReadPinned(pin,1048576));
  if(document.RootElement.GetProperty("Contract").GetString()!=Version||!document.RootElement.GetProperty("KeepWorkflowAndRawHealthUnchanged").GetBoolean())throw new InvalidDataException("RESEARCH.READINESS.PROFILE_CONTRACT");
 }
 public void Record(ResearchWorkflowGroupOutcome group)
 {
  var snapshots=group.Actual.Snapshots;var decisions=group.Actual.Decisions;
  if(snapshots.Length!=4||decisions.Length!=20||snapshots.Select(s=>s.Identity.StrategyCode).Distinct().Count()!=4)throw new InvalidDataException("RESEARCH.READINESS.MISSING_GROUP_RECORDS");
  foreach(var snapshot in snapshots){var own=decisions.Where(d=>d.Identity==snapshot.Identity&&d.SnapshotHash==snapshot.SnapshotHash).ToArray();if(own.Length!=5||own.Select(d=>d.Operator).Distinct().Count()!=5)throw new InvalidDataException("RESEARCH.READINESS.MISSING_OPERATOR_RECORDS");foreach(var decision in own){if(!recorded.Add(decision.DecisionId))throw new InvalidDataException("RESEARCH.READINESS.DUPLICATE_RECORD");if(TryClassify(snapshot,decision,rawSourceSha256,out var proof))proofs.Add(proof!);}}
 }
 public ResearchSourceReadinessReport Report(ResearchActualCorpusHealth raw)
 {
  var unexpected=raw.TechnicalStops-proofs.Count;
  return new(Version,profile,proofs.Count,raw.TechnicalStops,unexpected,raw.MissingDecisions,raw.FinancialEffectsObserved,unexpected==0&&raw.MissingDecisions==0&&!raw.FinancialEffectsObserved,proofs.ToImmutableArray());
 }
 public static bool TryClassify(EsDailyStrategySnapshot snapshot,EsDailyOperatorResult decision,string rawSha,out ResearchSourceUnavailableProof? proof)
 {
  proof=null;
  if(rawSha.Length!=64||!rawSha.All(char.IsAsciiHexDigitLower)||snapshot.SnapshotHash is null||decision.Identity!=snapshot.Identity||decision.SnapshotHash!=snapshot.SnapshotHash||decision.ExecutionStatus!=EsDailyExecutionStatus.Evaluated||decision.IncidentCategory is not null||decision.Operator!=EsDailyOperator.RegimeDiscovery||decision.BusinessDecision!=EsDailyBusinessDecision.InputUnavailable||decision.ReasonCode!="RD.INPUT_UNAVAILABLE")return false;
  var missing=decision.Checks.Where(c=>c.State=="InputUnavailable").ToArray();
  if(missing.Length!=1||missing[0].RuleCode!="RD.INPUT_UNAVAILABLE"||missing[0].MissingFields.Length!=1||missing[0].MissingFields[0]!="DcIndicators.UsableCohort"||decision.Checks.SelectMany(c=>c.MissingFields).Any(f=>f!="DcIndicators.UsableCohort"))return false;
  if(EsDailySnapshotWire.Hash(snapshot,new(128,4*1024*1024,100000))!=snapshot.SnapshotHash)return false;
  if(snapshot.DcIndicators.Status!=EsDailyFieldStatus.Present||snapshot.DcIndicators.Value is not{} dc||dc.Valid.Status!=EsDailyFieldStatus.Present||dc.Valid.Value?.Value!=true||dc.Warm.Status!=EsDailyFieldStatus.Present||dc.Warm.Value?.Value!=false||snapshot.ObservationCut.Status!=EsDailyFieldStatus.Present||snapshot.ObservationCut.Value is not{} cut)return false;
  var absent=ImmutableArray.CreateBuilder<string>();
  foreach(var (name,field) in new[]{("EMA20",dc.Ema20),("EMA50",dc.Ema50),("EMA200",dc.Ema200)}){
   if(field.Status==EsDailyFieldStatus.NotCaptured&&field.Value is null&&field.Reason==$"Actual causal {name} seed is incomplete.")absent.Add(name);
   else if(!NormalNumber(field))return false;
  }
  if(string.Join(",",absent) is not("EMA200" or "EMA50,EMA200" or "EMA20,EMA50,EMA200")||!NormalNumber(dc.Atr14)||!Integer(dc.BarEndNs,out var bar)||!Integer(dc.PublishedNs,out var published)||!Integer(dc.AvailableNs,out var available)||!Integer(cut.KnowledgeCutNs,out var knowledge)||!Integer(cut.SourceOrdinal,out var ordinal)||bar>long.MaxValue-1000000000||bar+1000000000!=published||published!=available||available>knowledge)return false;
  if(!Receipt(dc.EmaReceipt,rawSha,available,ordinal,out var ema)||!Receipt(dc.AtrReceipt,rawSha,available,ordinal,out var atr))return false;
  var rawHash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(decision,Wire)));
  proof=new(decision.DecisionId,snapshot.SnapshotHash,snapshot.Identity,rawHash,rawSha,bar,published,knowledge,ordinal,absent.ToImmutable(),true,false,ema!,atr!);return true;
 }
 static bool Receipt(EsDailyField<EsDailySourceReceipt> field,string sha,long available,long originalOrdinal,out EsDailySourceReceipt? receipt)
 {
  receipt=field.Status==EsDailyFieldStatus.Present?field.Value:null;if(receipt is not{} r)return false;
  return Text(r.SourceId,"ResearchCausalCompletedBar/"+sha)&&Text(r.PayloadSha256,sha)&&Text(r.SourceVersion,"Declared.CompletedBarPlusOneSecond.PublicationAvailability.v1")&&Text(r.ClockDomain,"HistoricalModeledAvailability.UTC")&&Integer(r.CalculatedNs,out var calculated)&&calculated==available&&Integer(r.AvailableNs,out var receiptAvailable)&&receiptAvailable==available&&Integer(r.SourceOrdinal,out var sourceOrdinal)&&sourceOrdinal<=originalOrdinal;
 }
 static bool Text(EsDailyField<string> field,string expected)=>field.Status==EsDailyFieldStatus.Present&&field.Value==expected;
 static bool Integer(EsDailyField<EsDailyNumber> field,out long number){number=0;return field.Status==EsDailyFieldStatus.Present&&field.Value is{NumericType:EsDailyNumericType.Int64} n&&long.TryParse(n.ExactText,NumberStyles.None,CultureInfo.InvariantCulture,out number)&&number>0;}
 static bool NormalNumber(EsDailyField<EsDailyNumber> field)=>field.Status==EsDailyFieldStatus.Present&&field.Value is{NumericType:EsDailyNumericType.Float64,ProducerVersion:"ActualNormalAccumulator.ResearchSource.v1",BitsHex: {} bits}&&bits.Length==16&&bits.All(char.IsAsciiHexDigit)&&ulong.TryParse(bits,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var encoded)&&double.IsFinite(BitConverter.UInt64BitsToDouble(encoded))&&BitConverter.UInt64BitsToDouble(encoded)>0;
}
