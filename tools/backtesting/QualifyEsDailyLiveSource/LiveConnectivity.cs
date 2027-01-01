using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Framework.MarketData.DataBento;
using TomasAI.IFM.Framework.MarketData.DataBento.Interop;
using TomasAI.IFM.Shared.MarketData.Definitions;
namespace IFM.Qualification.EsDailyLiveSource;
public sealed record LiveConnectivityRequest(string ReferencePath,string ReferenceSha256,string RawSymbol,string Contract,ushort PublisherId,uint InstrumentId,string OutputDirectory,int ObserveMilliseconds=45000);
/// <summary>SDK connectivity only. No history, strategy, database or financial service.</summary>
public static class LiveConnectivity
{
 public static async Task<int> RunAsync(string path)
 {
  var q=JsonSerializer.Deserialize<LiveConnectivityRequest>(File.ReadAllBytes(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("Request missing.");
  if(!Path.IsPathFullyQualified(q.ReferencePath)||!File.Exists(q.ReferencePath)||q.ReferenceSha256.Length!=64||!Path.IsPathFullyQualified(q.OutputDirectory)||Directory.Exists(q.OutputDirectory)||File.Exists(q.OutputDirectory)||q.ObserveMilliseconds is<1000 or>45000||q.PublisherId==0||q.InstrumentId==0||string.IsNullOrWhiteSpace(q.RawSymbol)||q.Contract is not{Length:10}||!q.Contract.StartsWith("ES",StringComparison.Ordinal))throw new InvalidDataException("Pinned current reference, finite scope and fresh output required.");
  using(var f=File.OpenRead(q.ReferencePath))if(!Convert.ToHexStringLower(SHA256.HashData(f)).Equals(q.ReferenceSha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Reference changed.");
  if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DATABENTO_API_KEY")))throw new InvalidDataException("Existing licensed credential unavailable.");
  var started=DateTimeOffset.UtcNow;var watch=Stopwatch.StartNew();
  var o=DatabentoFeedOptions.ForProfile(FeedDeploymentProfile.Development,"GLBX.MDP3")with{DataSource=FeedDataSourceMode.DatabentoLive,CpuAffinity=new(){Mode=CpuAffinityMode.Unpinned,RequirePerformanceCore=false},ThreadPriority=new(),Memory=new(){LockRingMemory=false},GarbageCollection=new(){EnableSustainedLowLatency=false},Numa=new(){Mode=NumaLocalityMode.Disabled},CoreIsolation=new(){Mode=FeedCoreIsolationMode.PinnedOnly},TradeReplayStartTimestampNanoseconds=0,StatisticsReplayStartTimestampNanoseconds=0};
  using var feed=new DatabentoFeedFactory().CreateTickerFeed(o);TickerInstrumentRegistration? registration=null;ISynchronousBatchReader<MarketDataBatch64>? reader=null;Task? drain=null;
  long quotes=0,trades=0,other=0,wrong=0,first=0,last=0;string? failure=null;bool stopped=false;
  try{
   feed.Subscribe([new(q.RawSymbol,DatabentoInputSymbology.RawSymbol,MarketDataKinds.Quote|MarketDataKinds.Trade)],TimeSpan.FromSeconds(10));
   feed.Start(TimeSpan.FromSeconds(30),_=>{var rs=feed.GetInstruments();if(rs.Count!=1)throw new InvalidDataException("One current ES instrument required.");registration=rs[0];if((registration.Instrument.PublisherId!=0&&registration.Instrument.PublisherId!=q.PublisherId)||registration.Instrument.InstrumentId!=q.InstrumentId)throw new InvalidDataException("Actual live instrument differs from reviewed reference.");reader=feed.GetReader(registration.Instrument);});
   drain=Task.Run(()=>{while(true){MarketDataBatch64 b;try{b=reader!.Read(Timeout.InfiniteTimeSpan);}catch(EndOfStreamException){return;}using(b)foreach(ref readonly var r in b.Records){if(r.Header.RecordKind is MarketRecordKind.Quote or MarketRecordKind.Trade){if(r.Header.PublisherId!=q.PublisherId||r.Header.InstrumentId!=q.InstrumentId)wrong++;if(first==0)first=r.Header.EventTimestampNanoseconds;last=r.Header.EventTimestampNanoseconds;}switch(r.Header.RecordKind){case MarketRecordKind.Quote:quotes++;break;case MarketRecordKind.Trade:trades++;break;default:other++;break;}}}});
   await Task.Delay(q.ObserveMilliseconds).ConfigureAwait(false);
  }catch(Exception e){failure=e.GetType().Name;}
  finally{try{feed.Stop(TimeSpan.FromSeconds(20));if(drain is not null)await drain.WaitAsync(TimeSpan.FromSeconds(10));stopped=true;}catch(Exception e){failure??="NormalStop:"+e.GetType().Name;}watch.Stop();}
  var health=feed.GetHealth();var recent=last>=(started.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100-60_000_000_000L&&last<=(DateTimeOffset.UtcNow.UtcTicks-DateTimeOffset.UnixEpoch.UtcTicks)*100+5_000_000_000L;var pass=failure is null&&stopped&&quotes>0&&trades>0&&wrong==0&&recent&&health.State==FeedState.Stopped;
  Directory.CreateDirectory(q.OutputDirectory);
  var result=new{Schema="IFM.IN04.IsolatedActualLiveConnectivityOnly.v1",Passed=pass,Failure=failure,StartedUtc=started,FinishedUtc=DateTimeOffset.UtcNow,PhysicalMilliseconds=watch.Elapsed.TotalMilliseconds,Dataset="GLBX.MDP3",Source="DatabentoLive",q.RawSymbol,q.Contract,q.PublisherId,q.InstrumentId,q.ReferencePath,q.ReferenceSha256,ActualRegistration=registration,Quotes=quotes,Trades=trades,OtherRecords=other,WrongInstruments=wrong,RecentPhysicalLiveData=recent,RegistrationPublisherZeroAllowedOnlyBeforeActualWireValidation=true,FreshOnTheRunQueryPerformed=false,FirstEventNs=first,LastEventNs=last,NormalStop=stopped,Health=health.State.ToString(),TerminalStatus=health.TerminalStatus.ToString(),HistoricalDefinitionsQueried=false,HistoricalDataDownloaded=false,SourceReplayRequested=false,FinancialExecutionEnabled=false,DevelopmentApplicationStarted=false,DatabaseConnected=false,BrokerConstructed=false,NativeItiWorkflowEvaluated=false,InWindowLiveWorkflowQualified=false,Scope="SDK connection/current reference/quotes and trades only; not source-host or RTH workflow qualification."};
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"live-connectivity.json"),JsonSerializer.SerializeToUtf8Bytes(result,new JsonSerializerOptions{WriteIndented=true}));
  Console.WriteLine(JsonSerializer.Serialize(new{Passed=pass,Quotes=quotes,Trades=trades,NormalStop=stopped,FinancialExecutionEnabled=false}));return pass?0:2;
 }
}
