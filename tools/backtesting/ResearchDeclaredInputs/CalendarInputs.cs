using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Application.MarketData.Databento.Historical;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;
namespace Ifm.ResearchDeclaredInputs;
public sealed record DeclaredCalendarSettings(string Schema,string Classification,string Policy,DateOnly[] ConfiguredHolidays,IReadOnlyDictionary<DateOnly,TimeOnly> ConfiguredEarlyCloses,string AvailabilityModel,string OriginalExchangeCalendarDownloadEvidence);
public static class CalendarInputs
{
 public static readonly DeclaredCalendarSettings Settings=new("SP15.DeclaredCSharpCalendar.v1","DeclaredModelWithActualCSharpCalendarDerivation","CmeFuturesMarketSessionCalendar.DefaultConfiguration",[],new Dictionary<DateOnly,TimeOnly>(),"Deterministic historical simulation query available at original modeled snapshot knowledge cut; not physical/historical download observation","Absent");
 public static EsDailyStrategySnapshot Apply(EsDailyStrategySnapshot original,DeclaredCalendarSettings settings,EsDailyCanonicalLimits limits)
 {
  if(settings.Schema!=Settings.Schema||settings.Classification!=Settings.Classification||settings.Policy!=Settings.Policy||settings.AvailabilityModel!=Settings.AvailabilityModel||settings.OriginalExchangeCalendarDownloadEvidence!="Absent"||settings.ConfiguredHolidays.Length!=0||settings.ConfiguredEarlyCloses.Count!=0)throw new InvalidDataException("RESEARCH.EXPLICIT_CALENDAR_MODEL_REQUIRED");
  var calendar=new CmeFuturesMarketSessionCalendar(settings.ConfiguredHolidays,settings.ConfiguredEarlyCloses);var prior=original.InstrumentSession.Value??throw new InvalidDataException("RESEARCH.ORIGINAL_SESSION_IDENTITY_REQUIRED");var date=DateOnly.ParseExact(prior.ValueDate.Value!,"yyyy-MM-dd",CultureInfo.InvariantCulture);var cut=long.Parse(original.ObservationCut.Value!.KnowledgeCutNs.Value!.ExactText!,CultureInfo.InvariantCulture);var owner=typeof(CmeFuturesMarketSessionCalendar).Assembly;var ownerSha=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(owner.Location)));
  EsDailyField<string> T(string s)=>EsDailyField<string>.Present(s);EsDailyField<EsDailyNumber> N(long n)=>EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","SP15.DeclaredCalendarQuery.v1",ExactText:n.ToString(CultureInfo.InvariantCulture)));long Ns(DateTime utc)=>checked((utc.Ticks-DateTime.UnixEpoch.Ticks)*100);
  var trading=calendar.IsTradingDate(date);var eastern=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var facts=prior with{CalendarId=T(typeof(CmeFuturesMarketSessionCalendar).FullName!),CalendarVersion=T(ownerSha+"/DefaultConfiguration"),ExchangeTimezone=T(eastern.Id),IsTradingSession=EsDailyField<EsDailyFlag>.Present(new(trading))};
  if(trading){var bounds=calendar.GetSession(date);var close=TimeZoneInfo.ConvertTime(bounds.EndUtc,eastern).TimeOfDay;facts=facts with{RthStartNs=N(Ns(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new(9,30)),eastern))),FlattenNs=N(Ns(EsDailySessionCoordinator.FlattenAt(calendar,date))),IsShortened=EsDailyField<EsDailyFlag>.Present(new(close<TimeSpan.FromHours(16)))};}
  var payload=JsonSerializer.SerializeToUtf8Bytes(new{settings,date,facts.CalendarId,facts.IsTradingSession,facts.RthStartNs,facts.FlattenNs,facts.IsShortened},EsDailySnapshotJson.CreateOptions());var receipt=new EsDailySourceReceipt{SourceId=T("DeclaredHistoricalCalendarQuery/"+ownerSha),SourceVersion=T(settings.Schema),ClockDomain=T("HistoricalModeledAvailability.UTC"),ObservedNs=N(cut),AvailableNs=N(cut),PayloadSha256=T(Convert.ToHexStringLower(SHA256.HashData(payload)))};
  var before=original.Identity;var scope=before.EvaluationScopeId+"/CalendarDerived.v1";var target=before.StrategyCode.ToString();var identity=before with{EvaluationScopeId=scope,EvaluationId=EsDailyCanonicalIdentity.EvaluationId(before.Namespace,scope,before.OriginalTriggerId,target,limits),SnapshotId=EsDailyCanonicalIdentity.SnapshotId(before.Namespace,scope,before.OriginalTriggerId,target,limits),GroupId=EsDailyCanonicalIdentity.GroupId(before.Namespace,scope,before.OriginalTriggerId,limits)};
  var result=original with{Identity=identity,SnapshotHash=null,InstrumentSession=EsDailyField<EsDailyInstrumentSession>.Present(facts,receipt)};return result with{SnapshotHash=EsDailySnapshotWire.Hash(result,limits)};
 }
}
