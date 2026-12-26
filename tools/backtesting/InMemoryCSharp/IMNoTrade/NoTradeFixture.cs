using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ifm.InMemoryCSharp;

public sealed record NoTradeCohort(string Id,DateTime BarEndUtc,DateTime PublishedUtc,DateTime AvailableUtc,
    double Atr14,decimal Ema20,decimal Ema50,decimal Ema200);
public readonly record struct NoTradeSourceRow(long Ordinal,DateTime EventUtc,DateTime AvailableUtc,decimal Price,long Size,string CohortId);
public sealed record NoTradeInput(string Schema,string CaseId,string Classification,string TriggerClassification,
    string Contract,DateOnly Session,int PublisherId,uint InstrumentId,DateTime PreparationAvailableUtc,
    DateTime RthOpenUtc,DateTime RthEndUtc,DateTime FlattenUtc,decimal Bid,decimal Ask,long BidSize,long AskSize,
    string CalendarPolicy,ImmutableArray<NoTradeCohort> Cohorts,ImmutableArray<NoTradeSourceRow> Rows,
    long TriggerOrdinal,bool FinancialExecutionAllowed,bool LiveBrokerAllowed);
public sealed record PreparedNoTradeInput(NoTradeInput Input,string Sha256);
public static class NoTradeFixture
{
    public const string Version="IFM.InMemoryCSharp.MorningBullNoTrade.v1";
    public static PreparedNoTradeInput Load(InputPin pin)
    {
        if(pin.MaximumBytes is <1 or >65536)throw new InvalidDataException("IM.NOTRADE.FIXTURE_BOUND");
        using var file=new FileStream(pin.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length is <1 or >65536||file.Length>pin.MaximumBytes)throw new InvalidDataException("IM.NOTRADE.FIXTURE_BOUND");
        var bytes=new byte[(int)file.Length];file.ReadExactly(bytes);if(file.ReadByte()!=-1||Convert.ToHexStringLower(SHA256.HashData(bytes))!=pin.Sha256)throw new InvalidDataException("IM.NOTRADE.FIXTURE_PIN");
        var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=12};
        var input=JsonSerializer.Deserialize<NoTradeInput>(bytes,options)??throw new InvalidDataException("IM.NOTRADE.FIXTURE_REQUIRED");
        Validate(input);return new(input,pin.Sha256);
    }
    public static void Validate(NoTradeInput input)
    {
        if(input.Schema!=Version||input.Classification!="SyntheticControlled"||input.TriggerClassification!="ExplicitSuppliedIntent.NoObservedNativeItiClaim"||
            input.FinancialExecutionAllowed||input.LiveBrokerAllowed||input.Contract!="ES20261218"||input.Session!=new DateOnly(2026,11,4)||
            input.CaseId!="IM06.MorningBull.CompletePrefixNoWave.v1"||input.Rows.IsDefault||input.Rows.Length!=2||input.Cohorts.IsDefault||input.Cohorts.Length!=2||
            input.PublisherId is <1 or >ushort.MaxValue||input.InstrumentId==0||input.TriggerOrdinal!=2||input.Bid<=0||input.Ask<input.Bid||input.Bid%.25m!=0||input.Ask%.25m!=0||input.BidSize<=0||input.AskSize<=0||
            input.CalendarPolicy!="FMP.CalendarCoverage.v1")throw new InvalidDataException("IM.NOTRADE.EXPLICIT_CASE_SCOPE");
        var expectedOpen=new DateTime(2026,11,4,14,30,0,DateTimeKind.Utc);
        if(new[]{input.PreparationAvailableUtc,input.RthOpenUtc,input.RthEndUtc,input.FlattenUtc}.Any(d=>d.Kind!=DateTimeKind.Utc)||input.RthOpenUtc!=expectedOpen||input.RthEndUtc!=expectedOpen.AddHours(6.5)||input.FlattenUtc!=expectedOpen.AddHours(6).AddMinutes(25)||
            input.PreparationAvailableUtc!=expectedOpen.AddSeconds(-2)||input.Rows[0].EventUtc!=expectedOpen.AddSeconds(-1)||input.Rows[1].EventUtc!=expectedOpen.AddSeconds(1))
            throw new InvalidDataException("IM.NOTRADE.AUTHORED_TIMES");
        for(int i=0;i<input.Rows.Length;i++)
        {
            var row=input.Rows[i];var cohort=input.Cohorts.SingleOrDefault(c=>c.Id==row.CohortId)??throw new InvalidDataException("IM.NOTRADE.COHORT_REQUIRED");
            if(row.Ordinal!=i+1||row.EventUtc.Kind!=DateTimeKind.Utc||row.AvailableUtc.Kind!=DateTimeKind.Utc||row.AvailableUtc<row.EventUtc||row.Price<=0||row.Price%.25m!=0||row.Size<=0||
                cohort.BarEndUtc.Kind!=DateTimeKind.Utc||cohort.PublishedUtc.Kind!=DateTimeKind.Utc||cohort.AvailableUtc.Kind!=DateTimeKind.Utc||cohort.BarEndUtc>cohort.PublishedUtc||cohort.PublishedUtc>cohort.AvailableUtc||cohort.AvailableUtc>row.EventUtc||
                !double.IsFinite(cohort.Atr14)||cohort.Atr14<=0||cohort.Ema20<=0||cohort.Ema50<=0||cohort.Ema200<=0)
                throw new InvalidDataException("IM.NOTRADE.CAUSAL_SOURCE_OR_COHORT");
        }
        if(input.Rows[0].Price!=input.Rows[1].Price||input.Cohorts[0].BarEndUtc!=expectedOpen.AddMinutes(-5)||input.Cohorts[1].BarEndUtc!=expectedOpen||
            input.Cohorts[1].PublishedUtc!=expectedOpen.AddMilliseconds(500)||input.Cohorts[1].AvailableUtc!=expectedOpen.AddMilliseconds(500))
            throw new InvalidDataException("IM.NOTRADE.INDEPENDENT_ABSENCE_RECIPE");
    }
}
