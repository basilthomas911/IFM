using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Shared.Storage;
namespace IFM.Qualification.EsDailyLiveSource;

public sealed record LiveSourceDatabaseIdentity(string Database,uint? DatabaseOid);
public sealed record LiveSourceDatabaseExpectations(ImmutableDictionary<string,LiveSourceDatabaseIdentity> Connections);
public sealed record LiveExchangeEarlyClose(DateOnly Date,TimeOnly LocalClose);
public sealed record LiveExchangeCalendarInput(int Version,string TimeZone,ImmutableArray<DateOnly> Holidays,
 ImmutableArray<LiveExchangeEarlyClose> EarlyCloses,string InputScope)
{
 public CmeFuturesMarketSessionCalendar Create()
 {
  if(Version!=1||TimeZone!="America/New_York"||Holidays.IsDefault||EarlyCloses.IsDefault||string.IsNullOrWhiteSpace(InputScope)||
   Holidays.Distinct().Count()!=Holidays.Length||EarlyCloses.Select(x=>x.Date).Distinct().Count()!=EarlyCloses.Length||
   Holidays.Any(d=>d==default)||EarlyCloses.Any(x=>x.Date==default||x.LocalClose<=new TimeOnly(9,30)||x.LocalClose>=new TimeOnly(17,0)||Holidays.Contains(x.Date)))
   throw new InvalidDataException("LIVE.EXPLICIT_EXCHANGE_CALENDAR_INVALID");
  return new(Holidays,EarlyCloses.ToDictionary(x=>x.Date,x=>x.LocalClose));
 }
}

/// <summary>Explicit source identities and calendar data are resolved only during cold preparation.</summary>
public static class LivePreparationBindings
{
 public static readonly ImmutableArray<string> ConnectionNames=["ConfigurationDbConnection","SecuritiesDbConnection","EventSourceActorDbConnection","ReferenceDbConnection","MarketDataDbConnection"];
 public static (DbConnectionSettings Settings,LiveSourceDatabaseExpectations Expectations) ReadSources(IConfiguration config)
 {
  var section=config.GetSection("IN04:SourceConnections");var entries=section.GetChildren().ToArray();
  if(entries.Length!=0&&(entries.Length!=5||entries.Any(x=>!ConnectionNames.Contains(x.Key))))throw new InvalidDataException("LIVE.EXPLICIT_FIVE_SOURCE_BINDINGS_REQUIRED");
  var result=new DbConnectionSettings();var expected=ImmutableDictionary.CreateBuilder<string,LiveSourceDatabaseIdentity>(StringComparer.Ordinal);
  foreach(var name in ConnectionNames){
   var item=section.GetSection(name);if(item.GetChildren().Any(x=>x.Key is not("Database" or "EnvironmentVariable" or "ExpectedDatabaseOid")))throw new InvalidDataException("LIVE.EXPLICIT_SOURCE_PROPERTY_UNKNOWN: "+name);
   var environment=item["EnvironmentVariable"]??config[LiveReadOnlyPreparationSources.ConnectionEnvironmentKey];
   if(string.IsNullOrWhiteSpace(environment)||environment.Length>128||environment.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not('_' or '.' or ':' or '-')))throw new InvalidDataException("LIVE.SOURCE_ENVIRONMENT_NAME_INVALID");
   var raw=Environment.GetEnvironmentVariable(environment);if(string.IsNullOrWhiteSpace(raw))throw new InvalidDataException("LIVE.SOURCE_CONNECTION_UNAVAILABLE: "+name);
   var builder=new NpgsqlConnectionStringBuilder(raw);
   if(entries.Length!=0){var database=item["Database"];if(string.IsNullOrWhiteSpace(database))throw new InvalidDataException("LIVE.EXPLICIT_SOURCE_DATABASE_REQUIRED: "+name);builder.Database=database;}
   if(string.IsNullOrWhiteSpace(builder.Database))throw new InvalidDataException("LIVE.SOURCE_DATABASE_IDENTITY_REQUIRED");
   uint? oid=null;if(item["ExpectedDatabaseOid"] is{} text){if(!uint.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var parsed)||parsed==0)throw new InvalidDataException("LIVE.SOURCE_DATABASE_OID_INVALID");oid=parsed;}
   result.Add(name,builder.ConnectionString,"System.Data.Postgres");expected.Add(name,new(builder.Database,oid));
  }
  return(result,new(expected.ToImmutable()));
 }
 public static (LiveExchangeCalendarInput Input,string Sha256) ReadCalendar(IConfiguration config)
 {
  var path=config["IN04:ExchangeCalendar:Path"];var sha=config["IN04:ExchangeCalendar:Sha256"];
  if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)||!File.Exists(path)||sha?.Length!=64||!sha.All(Uri.IsHexDigit))throw new InvalidDataException("LIVE.PINNED_EXPLICIT_EXCHANGE_CALENDAR_REQUIRED");
  var info=new FileInfo(path);if(info.Length is<=0 or>65536)throw new InvalidDataException("LIVE.EXCHANGE_CALENDAR_SIZE_INVALID");
  var bytes=File.ReadAllBytes(path);var actual=Convert.ToHexStringLower(SHA256.HashData(bytes));if(!actual.Equals(sha,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("LIVE.EXCHANGE_CALENDAR_PIN_CHANGED");
  try{
   using var document=JsonDocument.Parse(bytes);var root=document.RootElement;
   var input=new LiveExchangeCalendarInput(root.GetProperty("Version").GetInt32(),root.GetProperty("TimeZone").GetString()!,
    root.GetProperty("Holidays").EnumerateArray().Select(x=>DateOnly.ParseExact(x.GetString()!,"yyyy-MM-dd",CultureInfo.InvariantCulture)).ToImmutableArray(),
    root.GetProperty("EarlyCloses").EnumerateArray().Select(x=>new LiveExchangeEarlyClose(DateOnly.ParseExact(x.GetProperty("Date").GetString()!,"yyyy-MM-dd",CultureInfo.InvariantCulture),TimeOnly.ParseExact(x.GetProperty("LocalClose").GetString()!,"HH:mm",CultureInfo.InvariantCulture))).ToImmutableArray(),root.GetProperty("InputScope").GetString()!);
   _=input.Create();return(input,actual);
  }catch(Exception error)when(error is JsonException or KeyNotFoundException or FormatException or InvalidOperationException){throw new InvalidDataException("LIVE.EXPLICIT_EXCHANGE_CALENDAR_INVALID",error);}
 }
}
