using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Application.Storage.EsDailySnapshot.Binary;
namespace IFM.Qualification.EsDailyLiveSource;

/// <summary>Cold control only. Credentials remain in the existing named environment variable;
/// this request contains its normal configuration file pin, never the resolved DSN.</summary>
public sealed record LivePreparationControlRequest(string ConfigurationPath,string ConfigurationSha256,string OutputDirectory,
 bool PermitActualSourceReads=false,int DeadlineMilliseconds=180000)
{
 public void Validate()
 {
  if(!PermitActualSourceReads||!Path.IsPathFullyQualified(ConfigurationPath)||!File.Exists(ConfigurationPath)||
   ConfigurationSha256.Length!=64||!ConfigurationSha256.All(Uri.IsHexDigit)||!Path.IsPathFullyQualified(OutputDirectory)||
   Directory.Exists(OutputDirectory)||File.Exists(OutputDirectory)||DeadlineMilliseconds is<1000 or>300000)
   throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: explicit actual-read permission, pinned configuration, fresh output and finite deadline required.");
 }
}

public static class LivePreparationControl
{
 public static async Task<int> InspectAsync(string requestPath)
 {
  var q=JsonSerializer.Deserialize<LivePreparationControlRequest>(File.ReadAllBytes(requestPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
   ??throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: request missing.");q.Validate();
  var config=ReadConfiguration(q);var clock=TimeProvider.System;var calendar=LivePreparationBindings.ReadCalendar(config).Input.Create();
  using var deadline=new CancellationTokenSource(q.DeadlineMilliseconds);
  var sources=LiveReadOnlyPreparationSources.Create(config,clock,calendar);
  var proof=await LiveReadOnlyPreparationSources.VerifyReadOnlySessionsAsync(sources,deadline.Token).ConfigureAwait(false);
  Directory.CreateDirectory(q.OutputDirectory);
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"readonly-sessions.mpk"),EsDailyBinaryAuditCodec.Encode(proof),deadline.Token).ConfigureAwait(false);
  var result=await LiveReadOnlyPreparationSources.InspectVerifiedAsync(sources,config,clock,calendar,deadline.Token).ConfigureAwait(false);
  var receipt=new LivePreparationInspectionReceipt(result,q.ConfigurationSha256,q.DeadlineMilliseconds,false,false,false,false);
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"inspection-receipt.mpk"),EsDailyBinaryAuditCodec.Encode(receipt),deadline.Token).ConfigureAwait(false);
  Console.WriteLine("Cold-owner inspection saved; OwnerDataReady="+result.OwnerDataReady+"; SDK feed started=false.");return result.OwnerDataReady?0:2;
 }
 public static async Task<int> RunAsync(string requestPath)
 {
  var q=JsonSerializer.Deserialize<LivePreparationControlRequest>(File.ReadAllBytes(requestPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
   ??throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: request missing.");
  q.Validate();
  var config=ReadConfiguration(q);
  var clock=TimeProvider.System;var calendar=LivePreparationBindings.ReadCalendar(config).Input.Create();
  using var deadline=new CancellationTokenSource(q.DeadlineMilliseconds);
  // Explicit direct read-only query composition. No API server, message bus, actor startup,
  // command worker, projector, broker or financial owner is registered or started here.
  var sources=LiveReadOnlyPreparationSources.Create(config,clock,calendar);
  var proof=await LiveReadOnlyPreparationSources.VerifyReadOnlySessionsAsync(sources,deadline.Token).ConfigureAwait(false);
  Directory.CreateDirectory(q.OutputDirectory);
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"readonly-sessions.mpk"),EsDailyBinaryAuditCodec.Encode(proof),deadline.Token).ConfigureAwait(false);
  var receipt=await LiveSessionPreparationCapture.CaptureVerifiedAsync(sources,config,calendar,clock,Path.Combine(q.OutputDirectory,"prepared"),deadline.Token).ConfigureAwait(false);
  var report=new LivePreparationControlReceipt(receipt,q.ConfigurationSha256,q.DeadlineMilliseconds,false,false,false);
  await File.WriteAllBytesAsync(Path.Combine(q.OutputDirectory,"capture-receipt.mpk"),EsDailyBinaryAuditCodec.Encode(report),deadline.Token).ConfigureAwait(false);
  Console.WriteLine("Current-session preparation saved: "+receipt.ManifestPath+"; SHA256="+receipt.ManifestSha256);
  return 0;
 }
 public static IConfigurationRoot ReadConfiguration(LivePreparationControlRequest q)
 {
  var info=new FileInfo(q.ConfigurationPath);if(info.Length<=0||info.Length>4*1024*1024)throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: configuration size invalid.");
  var bytes=File.ReadAllBytes(q.ConfigurationPath);
  if(!Convert.ToHexStringLower(SHA256.HashData(bytes)).Equals(q.ConfigurationSha256,StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: configuration pin changed.");
  using var stream=new MemoryStream(bytes,writable:false);
  var config=new ConfigurationBuilder().AddJsonStream(stream).Build();
  if(config.GetValue("AppSettings:EsDailySnapshot:FinancialExecutionEnabled",false)||
   config.GetValue("AppSettings:IntrinsicTimeStrategyWorkflow:ExecuteDevelopmentOpenings",false))
   throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: financial execution and Development openings must be disabled.");
  var name=config["IN04:PostgresConnectionStringEnvironmentVariable"];
  if(string.IsNullOrWhiteSpace(name)||name.Length>128||name.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not('_' or '.' or ':' or '-')))
   throw new InvalidDataException("IN04.LIVE.PREPARATION_CONTROL: existing read-only source DSN environment-variable name missing.");
  return config;
 }
}
public sealed record LivePreparationControlReceipt(LivePreparationCaptureReceipt Preparation,string ConfigurationSha256,int DeadlineMilliseconds,
 bool DevelopmentStarted,bool FinancialExecutionEnabled,bool StrategyReplayRequested);
public sealed record LivePreparationInspectionReceipt(LiveColdOwnersReadiness Owners,string ConfigurationSha256,int DeadlineMilliseconds,
 bool SdkFeedStarted,bool DevelopmentStarted,bool FinancialExecutionEnabled,bool StrategyReplayRequested);

