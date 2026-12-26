using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotFinancialNativeJournal;
using Ifm.SnapshotNativeTape;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared;
using TomasAI.IFM.Domain.MarketData.Analytics.Shared.ViewModels;
using TomasAI.IFM.Domain.MarketData.Analytics.FuturesItiSignal.Command.Model;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;
using TomasAI.IFM.Domain.Trade.Strategy.Workflow.IntrinsicTime.EsDaily.Session;
using TomasAI.IFM.Domain.Reference.Shared.ParameterSets;
using TomasAI.IFM.Shared.EventModelActor;
public sealed class CalibrationTests
{
 static readonly string Repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../"));
 static readonly string Root=Path.Combine(Repo,".artifacts/sp12/morning-bull-native-calibration-v1");
 static readonly string Original=Path.Combine(Repo,".artifacts/sp12/causal-native-inputs-v3/source.dbn");
 static readonly EsDailySessionEntityId Id=new(Guid.Parse("75a2c110-7c2d-419f-bb32-7091aa51f4ad"),new(2026,11,4),"ES20261218","RawWithInitialBarCalibration.v1");
 static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
 static NativeJournalBinding Binding()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),Id,Guid.NewGuid(),1,10252,1,0,0,2048,64);
 static HeldNativeFactCalibration Load(){var path=Path.Combine(Root,"calibration.json");return new(new WorkerPinnedFile(path,new FileInfo(path).Length,Hash(File.ReadAllBytes(path))),Root,Binding(),Hash(File.ReadAllBytes(Original)),1048576,4096);}
 [Fact]public void Actual_held_loader_covers_every_original_trade_row_and_never_aliases_quotes_or_fills_missing_rows()
 {
  var rows=NativeTapeDataContract.ReadOriginal(File.ReadAllBytes(Original));using var calibration=Load();Assert.Equal(1710,rows.Length);Assert.Equal(1706,rows.Count(r=>r.Action=="T"));
  foreach(var row in rows){if(row.Action=="T")Assert.Equal(0x4024000000000000UL,BitConverter.DoubleToUInt64Bits(calibration.ReadOriginalRawOrdinal((ulong)row.Ordinal)));else Assert.Throws<InvalidDataException>(()=>calibration.ReadOriginalRawOrdinal((ulong)row.Ordinal));}
  Assert.Throws<InvalidDataException>(()=>calibration.ReadOriginalRawOrdinal(99999));
 }
 [Fact]public void Normal_capture_only_calculation_derives_threshold_from_declared_atr_without_strategy_or_outcome_input()
 {
  var state=new EsDailySessionCommandState();var activate=new ActivateEsDailySessionCommand{CommandId=Guid.NewGuid(),EntityId=Id,Subject=new(ActorType.Command,ActivateEsDailySessionCommand.Actor,ActivateEsDailySessionCommand.Verb,Id.Format()),Activation=new(){SourceEpoch=Guid.NewGuid(),CaptureOnly=true,SourceResolution="RawTrades.v1",RthOpenUtc=new(2026,11,4,14,30,0,DateTimeKind.Utc),FlattenUtc=new(2026,11,4,21,0,0,DateTimeKind.Utc),CalendarVersion="SyntheticControlled.ComponentOnly",History=new(Id.HistoryId,0,[],[]),AccountAlias="ControlledOnly",FundId=101,PortfolioId=7,Portfolio=new(Guid.NewGuid(),1,ParameterSchemaRegistry.EsDailyPortfolioComponent,new('b',64)),Guard=new(){ForecastMonth=new(2026,11,1),CalculationEventId=Guid.NewGuid()}}};Assert.True(activate.Execute(state).Success);
  using var calibration=Load();var detector=new ObservedDetector();var current=state.Definition!;long index=0;
  foreach(var row in NativeTapeDataContract.ReadOriginal(File.ReadAllBytes(Original)).Where(r=>r.Action=="T")){
   var atr=calibration.ReadOriginalRawOrdinal((ulong)row.Ordinal);var before=detector.Thresholds.Count;
   current=EsDailySessionCalculation.ObserveFacts(current,new(++index,row.EventNs,row.TradePrice,row.Size,new(){Atr14=atr}),detector);
   Assert.Equal(before+2,detector.Thresholds.Count);Assert.Equal(Math.Max(atr,10d),detector.Thresholds[before]);Assert.Equal(15d,detector.Thresholds[before+1]);Assert.Empty(current.Decisions);
  }
  Assert.Equal(1706,index);Assert.NotNull(current.BullNative);Assert.Equal(10d,current.BullNative!.Threshold);Assert.All(detector.Thresholds.Where((_,i)=>i%2==0),t=>Assert.Equal(10d,t));
 }
 [Fact]public void Policy_pins_actual_supplied_atr_bits_and_disclaims_historical_or_outcome_reconstruction()
 {
  using var provenance=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root,"provenance.json")));var p=provenance.RootElement;Assert.Equal("SyntheticControlled.HoldOriginalOpeningAtr14.v1",p.GetProperty("policy").GetString());Assert.False(p.GetProperty("historicalAtrTrajectoryRecovered").GetBoolean());Assert.False(p.GetProperty("inferredFromLockedThreshold").GetBoolean());Assert.False(p.GetProperty("expectedOracleRead").GetBoolean());Assert.False(p.GetProperty("calibrationChosenFromTradeOutcomes").GetBoolean());Assert.All(p.GetProperty("numericSources").EnumerateArray(),n=>Assert.Equal("4024000000000000",n.GetProperty("ExactBitsHex").GetString()));
 }
 sealed class ObservedDetector:IEsDailyNativeDetector
 {
  readonly EsDailyOriginalAsymmetricDetector normal=new();public readonly List<double> Thresholds=[];public string Policy=>normal.Policy;
  public FuturesItiSignalV2ReadModel? Advance(string contract,DateOnly date,DateTime atUtc,double price,double threshold,FuturesItiSignalV2ReadModel? previous){Thresholds.Add(threshold);return normal.Advance(contract,date,atUtc,price,threshold,previous);}
 }
}
