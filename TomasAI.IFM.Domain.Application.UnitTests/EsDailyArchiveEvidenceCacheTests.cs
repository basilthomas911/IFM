using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using TomasAI.IFM.Application.Api.Server.Core.Startup.ParameterSets;
using TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily;

namespace TomasAI.IFM.Domain.Application.UnitTests;

public sealed class EsDailyArchiveEvidenceCacheTests
{
    const long Second = 1_000_000_000;
    const long BarNs = 300 * Second;

    [Fact]
    public void Cached_evidence_never_bypasses_each_calls_publication_or_completed_bar_boundary()
    {
        var indicators = Ready();
        var end = indicators.End;
        var evidence = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(end + Second));
        Assert.Same(evidence, indicators.At(end + 2 * Second));
        Assert.Null(indicators.At(end));
        Assert.Null(indicators.At(end + Second - 1));
        Assert.Null(indicators.At(end - BarNs + Second));
        Assert.Same(evidence, indicators.At(end + BarNs + Second - 1));
        // A missing next completed bar remains unavailable after a ready call.
        Assert.Null(indicators.At(end + BarNs + Second));
        Assert.Same(evidence, indicators.At(end + Second));
    }

    [Fact]
    public void Every_applied_bar_replaces_evidence_and_preserves_original_identity_formula()
    {
        var indicators = Ready();
        var old = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        var oldBytes = MessagePack.MessagePackSerializer.Serialize(old);
        indicators.Apply(Bar(indicators.End));
        Assert.Null(indicators.At(indicators.End));
        var current = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        Assert.NotSame(old, current);
        Assert.Equal(indicators.End, current.BarEndNs);
        Assert.Equal(indicators.End + Second, current.PublishedNs);
        Assert.Equal(Identity($"archive-ema|ES20261218|{indicators.End}"), current.EmaEventId);
        Assert.Equal(Identity($"archive-atr|ES20261218|{indicators.End}"), current.AtrEventId);
        Assert.Equal(oldBytes, MessagePack.MessagePackSerializer.Serialize(old));
    }

    [Fact]
    public void Unscheduled_gap_discards_ready_evidence_and_requires_complete_new_ema_warmup()
    {
        var indicators = Ready();
        Assert.NotNull(indicators.At(indicators.End + Second));
        var restart = indicators.End + BarNs;
        for (var n = 0; n < 199; n++)
        {
            indicators.Apply(Bar(restart + n * BarNs));
            Assert.Null(indicators.At(indicators.End + Second));
        }
        indicators.Apply(Bar(restart + 199 * BarNs));
        Assert.NotNull(indicators.At(indicators.End + Second));
    }

    [Theory]
    [InlineData("2026-11-03T22:00:00Z", "2026-11-03T23:00:00Z")]
    [InlineData("2026-11-06T22:00:00Z", "2026-11-08T23:00:00Z")]
    public void Existing_scheduled_session_break_preserves_accumulators_but_not_evidence_instance(string before, string after)
    {
        var indicators = Ready(Ns(before));
        var old = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        indicators.Apply(Bar(Ns(after)));
        var current = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        Assert.NotSame(old, current);
        Assert.Equal(indicators.End, current.BarEndNs);
    }

    [Fact]
    public void Cached_evidence_is_an_immutable_scalar_value_and_record_copy_is_isolated()
    {
        var indicators = Ready();
        var evidence = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        Assert.True(typeof(EsDailyIndicatorEvidence).IsSealed);
        Assert.All(typeof(EsDailyIndicatorEvidence).GetProperties(), property =>
        {
            Assert.True(property.PropertyType.IsValueType);
            Assert.Contains(typeof(System.Runtime.CompilerServices.IsExternalInit),
                property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers());
        });
        var copy = evidence with { Ema20 = evidence.Ema20 + 10, EmaEventId = Guid.NewGuid() };
        Assert.NotSame(evidence, copy);
        Assert.NotEqual(evidence.Ema20, copy.Ema20);
        Assert.Same(evidence, indicators.At(indicators.End + Second));
    }

    [Fact]
    public void Invalid_apply_invalidates_cached_reference_without_accepting_invalid_bar_or_changing_values()
    {
        var indicators = Ready();
        var evidence = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        var invalid = Bar(indicators.End) with { High = 5990m };
        Assert.Throws<InvalidDataException>(() => indicators.Apply(invalid));
        var unchanged = Assert.IsType<EsDailyIndicatorEvidence>(indicators.At(indicators.End + Second));
        Assert.NotSame(evidence, unchanged);
        Assert.Equal(MessagePack.MessagePackSerializer.Serialize(evidence), MessagePack.MessagePackSerializer.Serialize(unchanged));
    }

    static IndicatorAccess Ready(long? end = null)
    {
        var indicators = new IndicatorAccess();
        var start = (end ?? Ns("2026-11-03T20:00:00Z")) - 200 * BarNs;
        for (var n = 0; n < 200; n++)
        {
            indicators.Apply(Bar(start + n * BarNs));
            if (n < 199) Assert.Null(indicators.At(indicators.End + Second));
        }
        return indicators;
    }

    static EsDailyArchiveBar Bar(long start) => new(start, start + BarNs, 6000m, 6003m, 5997m, 6001m, start + BarNs - Second);
    static long Ns(string utc) => EsDailyArchiveReplay.Ns(DateTimeOffset.Parse(utc).UtcDateTime);
    static Guid Identity(string value) => new(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));

    // Exercise the actual private accumulator; the product API stays unchanged.
    sealed class IndicatorAccess
    {
        static readonly Type Type = typeof(EsDailyArchiveReplay).GetNestedType("Indicators", BindingFlags.NonPublic)!;
        readonly object value = Activator.CreateInstance(Type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, ["ES20261218"], null)!;
        public long End { get; private set; }
        public EsDailyIndicatorEvidence? At(long ns) => (EsDailyIndicatorEvidence?)Type.GetMethod("At")!.Invoke(value, [ns]);
        public void Apply(EsDailyArchiveBar bar)
        {
            try { Type.GetMethod("Apply")!.Invoke(value, [bar]); }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); }
            End = bar.EndNs;
        }
    }
}
