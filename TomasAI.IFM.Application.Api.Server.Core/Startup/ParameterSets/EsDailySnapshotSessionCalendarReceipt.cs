using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.MarketData.Contracts.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
/// <summary>Actual local calendar-query observation, distinct from contract rollover or a calendar download.</summary>
public static class EsDailySnapshotSessionCalendarReceipt
{
 static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type,Lazy<string>> implementations=new();
 public static EsDailySourceReceipt Create(IMarketSessionCalendar owner,EsDailyInstrumentSession returned,long observedNs,long querySequence)
 {
  var type=owner.GetType();var implementation=implementations.GetValue(type,t=>new(()=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(t.Assembly.Location))))).Value;
  var payload=JsonSerializer.SerializeToUtf8Bytes(new{owner=type.FullName,implementation,returned.ValueDate,returned.CalendarId,returned.ExchangeTimezone,returned.IsTradingSession,returned.RthStartNs,returned.FlattenNs,returned.IsShortened},EsDailySnapshotJson.CreateOptions());
  return new(){SourceId=Text("OwningSessionCalendarQuery/"+type.FullName),SourceVersion=Text("SessionCalendarQuery.v1"),SourceEpoch=Text(type.Assembly.ManifestModule.ModuleVersionId.ToString("D")),SourceOrdinal=Number(querySequence,"querySequence"),ObservedNs=Number(observedNs),AvailableNs=Number(observedNs),PayloadSha256=Text(Convert.ToHexStringLower(SHA256.HashData(payload))),ClockDomain=Text("UTC")};
 }
 static EsDailyField<string> Text(string value)=>EsDailyField<string>.Present(value);
 static EsDailyField<EsDailyNumber> Number(long value,string unit="nanoseconds")=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,unit,"SessionCalendarQuery.v1",ExactText:value.ToString(CultureInfo.InvariantCulture)));
}
