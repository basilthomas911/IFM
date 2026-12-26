using System.Security.Cryptography;
using System.Text.Json;
using Ifm.SnapshotPresentationWire;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots;

namespace Ifm.SnapshotPresentationWire.UnitTests;
public sealed class WireTests
{
    static readonly JsonSerializerOptions Json=EsDailySnapshotJson.CreateOptions();
    static byte[] Bytes()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"page.json"));
    static SnapshotPresentationPage Page()=>JsonSerializer.Deserialize<SnapshotPresentationPage>(Bytes(),Json)!;
    [Fact]public void GenuineRetainedReadbackCSharpFixtureIsExactAndRoundtripsWithTwentyResults()
    {
        var bytes=Bytes();Assert.Equal(91661,bytes.Length);Assert.Equal("16dbc9dd0ee601bccecb1a96647c8847064b86682ddd66d751c1b8402b1ad138",Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var page=Page();Assert.Equal(PresentationWire.Version,page.Schema);Assert.Equal(4,page.Evaluations.Length);Assert.Equal(20,page.Evaluations.Sum(e=>e.Operators.Length));
        Assert.Equal(bytes,PresentationWire.Serialize(page));Assert.All(page.Evaluations,e=>Assert.StartsWith("esdaily.eval.v1:",e.EvaluationId));
    }
    [Theory][InlineData(long.MaxValue)][InlineData(long.MinValue)][InlineData(1793802780000000123L)][InlineData(-1L)]
    public void OriginalNanosecondsRemainExactStringsAndNeverDouble(long ns)
    {
        var field=EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","Original",ExactText:ns.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var time=PresentationWire.Time(field,EsDailyField<string>.Present("Original.UTC"));
        using var doc=JsonDocument.Parse(JsonSerializer.Serialize(time,Json));var value=doc.RootElement.GetProperty("exactNanoseconds");
        Assert.Equal(JsonValueKind.String,value.ValueKind);Assert.Equal(ns.ToString(System.Globalization.CultureInfo.InvariantCulture),value.GetString());Assert.Equal("UnixNanoseconds.v1",time.Encoding);
    }
    [Theory][InlineData("Assume UTC maybe")][InlineData("Local")][InlineData("UTC+Unknown")]
    public void UnknownClockDoesNotBecomeUtcFromSubstringOrDisplayText(string domain)
    {
        var time=PresentationWire.Time(EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Int64,"nanoseconds","Original",ExactText:"123")),EsDailyField<string>.Present(domain));
        Assert.Equal("Uninterpreted",time.Encoding);Assert.Equal("123",time.ExactNanoseconds);Assert.Equal(domain,time.ClockDomain);
    }
    [Fact]public void MissingOriginalTimestampHasNoCaptureOrExchangeFallback()
    {var time=PresentationWire.Time(EsDailyField<EsDailyNumber>.Missing("Original missing"),EsDailyField<string>.Present("UTC"));Assert.Null(time.ExactNanoseconds);Assert.Equal("NotCaptured",time.Status);Assert.Equal("Original missing",time.Reason);}
    [Fact]public void FloatSourceBitsArePreservedWithoutInterpretingThemAsInt64Time()
    {var time=PresentationWire.Time(EsDailyField<EsDailyNumber>.Present(new(EsDailyNumericType.Float64,"nanoseconds","Original",BitsHex:"7ff8000000000042")),EsDailyField<string>.Present("UTC"));Assert.Null(time.ExactNanoseconds);Assert.Equal("Uninterpreted",time.Encoding);Assert.Contains("7ff8000000000042",time.OriginalNumberJson);}
    [Fact]public void RiskApprovedAndUnknownFinancialObservationRemainSeparateInActualPersistedWire()
    {var bull=Assert.Single(Page().Evaluations,e=>e.Strategy=="MorningBull");Assert.True(bull.RiskApproved);Assert.Equal("NotObserved",bull.Financial.ObservationState);Assert.Equal("NotObserved",bull.Financial.HandoffDisposition);Assert.Empty(bull.Financial.ActualReceiptJson);}
    [Fact]public void ResponseLimitRejectsInsteadOfTruncatingOrRecursingIntoMemoryStreamWrites()
    {var error=Assert.Throws<InvalidDataException>(()=>PresentationWire.Serialize(Page(),4096));Assert.Contains("byte bound",error.Message);}
    [Fact]public void UnsupportedVersionFailsBeforeSerialization(){Assert.Throws<ArgumentException>(()=>PresentationWire.Serialize(Page() with{Schema="v9"}));}
    [Fact]public void AllFiveStoredExplanationsAndPriorHashesArePresentInEveryTarget()
    {foreach(var e in Page().Evaluations)for(var i=0;i<5;i++){var row=e.Operators[i];Assert.Equal(i+1,row.Ordinal);Assert.False(string.IsNullOrWhiteSpace(row.Explanation));Assert.Equal(i,row.PreviousResults.Length);Assert.Equal(64,row.ContentSha256!.Length);}}
}
