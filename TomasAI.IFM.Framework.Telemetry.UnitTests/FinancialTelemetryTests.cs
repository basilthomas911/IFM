using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using TomasAI.IFM.Framework.Telemetry.Financial;
using Xunit;

namespace TomasAI.IFM.Framework.Telemetry.UnitTests;

public sealed class FinancialTelemetryTests
{
    [Fact]
    public void Shared_financial_instruments_are_owned_by_framework_telemetry_without_storage_dependencies()
    {
        var owner = typeof(FinancialTelemetry).Assembly;
        Assert.Equal("TomasAI.IFM.Framework.Telemetry", owner.GetName().Name);
        Assert.DoesNotContain(owner.GetReferencedAssemblies(), assembly =>
            assembly.Name == "TomasAI.IFM.Application.Storage" || assembly.Name == "TomasAI.IFM.Domain.Portfolio");
        Assert.Equal("TomasAI.IFM.PortfolioFinancial", FinancialTelemetry.MeterName);
        Assert.Equal(FinancialTelemetry.MeterName, FinancialTelemetry.ActivitySource.Name);
    }

    [Fact]
    public void Financial_metric_names_units_and_bounded_outcome_tags_remain_compatible()
    {
        var measurements = new ConcurrentQueue<(string Name, string? Unit, double Value, KeyValuePair<string, object?>[] Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Meter.Name == FinancialTelemetry.MeterName) owner.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, instrument.Unit, value, tags.ToArray())));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, instrument.Unit, value, tags.ToArray())));
        listener.Start();

        FinancialTelemetry.Transaction(12.5, "committed");
        FinancialTelemetry.Lock(3.5);
        FinancialTelemetry.Retry();

        Assert.Contains(measurements, m => m.Name == "financial.transaction.duration" && m.Unit == "ms" && m.Value == 12.5);
        Assert.Contains(measurements, m => m.Name == "financial.authority.lock.duration" && m.Unit == "ms" && m.Value == 3.5);
        Assert.Contains(measurements, m => m.Name == "financial.transaction.rollback_retries" && m.Value == 1);
        Assert.Contains(measurements, m => m.Name == "financial.transaction.outcomes" && m.Value == 1);
        Assert.All(measurements, m => Assert.All(m.Tags, tag =>
        { Assert.Equal("outcome", tag.Key); Assert.Equal("committed", tag.Value); }));
    }

    [Fact]
    public void Throwing_metric_observers_cannot_escape_into_financial_operations()
    {
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        { if (instrument.Meter.Name == FinancialTelemetry.MeterName) owner.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<double>((_, _, _, _) => throw new InvalidOperationException("Observer failed"));
        listener.SetMeasurementEventCallback<long>((_, _, _, _) => throw new InvalidOperationException("Observer failed"));
        listener.Start();
        Assert.Null(Record.Exception(() => FinancialTelemetry.Transaction(1, "committed")));
        Assert.Null(Record.Exception(() => FinancialTelemetry.Lock(1)));
        Assert.Null(Record.Exception(FinancialTelemetry.Retry));
    }

    [Fact]
    public void Financial_spans_remain_in_the_callers_trace()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == FinancialTelemetry.MeterName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var parent = new Activity("caller").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var activity = FinancialTelemetry.ActivitySource.StartActivity("financial.transaction");
        Assert.NotNull(activity);
        Assert.Equal(parent.TraceId, activity.TraceId);
        Assert.Equal(parent.SpanId, activity.ParentSpanId);
    }
}
