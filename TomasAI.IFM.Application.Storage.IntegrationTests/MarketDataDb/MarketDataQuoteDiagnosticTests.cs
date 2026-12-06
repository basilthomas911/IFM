using Microsoft.Extensions.Logging;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.MarketDataDb;

public sealed class MarketDataQuoteDiagnosticTests
{
    [Fact]
    public void Successful_quote_logging_preserves_level_template_and_structured_values()
    {
        var logger = new CaptureLogger();
        var date = new DateOnly(2026, 12, 4);
        StorageDiagnosticLog.QuoteCompleted(logger, "MarketDataDbContext", "Quotes", "ES20261218", date, date, 17, 12.5);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("QuoteCompleted", entry.Id.Name);
        Assert.Equal(47814192, entry.Id.Id);
        Assert.Null(entry.Exception);
        Assert.Equal("{Component}.{Method} completed; UnderlyingContractId={UnderlyingContractId}; ExpiryDate={ExpiryDate}; ValueDate={ValueDate}; RowCount={RowCount}; ElapsedMilliseconds={ElapsedMilliseconds}", entry.State["{OriginalFormat}"]);
        Assert.Equal("ES20261218", entry.State["UnderlyingContractId"]);
        Assert.Equal(date, entry.State["ValueDate"]);
        Assert.Equal(date, entry.State["ExpiryDate"]);
        Assert.Equal(17, entry.State["RowCount"]);
        Assert.Equal(12.5, entry.State["ElapsedMilliseconds"]);
    }

    [Fact]
    public void Failed_quote_logging_preserves_exception_and_context_without_reservation_methods()
    {
        var logger = new CaptureLogger();
        var error = new InvalidOperationException("test persistence failure");
        var date = new DateOnly(2026, 12, 4);
        StorageDiagnosticLog.QuoteFailed(logger, error, "MarketDataDbContext", "Quotes", "ES20261218", date, date);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("QuoteFailed", entry.Id.Name);
        Assert.Equal(1970001374, entry.Id.Id);
        Assert.Same(error, entry.Exception);
        Assert.Equal("{Component}.{Method} failed; UnderlyingContractId={UnderlyingContractId}; ExpiryDate={ExpiryDate}; ValueDate={ValueDate}", entry.State["{OriginalFormat}"]);
        Assert.Equal("MarketDataDbContext", entry.State["Component"]);
        Assert.Equal("Quotes", entry.State["Method"]);
        Assert.Null(typeof(StorageDiagnosticLog).GetMethod("SlowReservation", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
        Assert.Null(typeof(StorageDiagnosticLog).GetMethod("ReservationConflict", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic));
    }

    sealed record Entry(LogLevel Level, EventId Id, Exception? Exception, Dictionary<string, object?> State);
    sealed class CaptureLogger : ILogger
    {
        public List<Entry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(new(logLevel, eventId, exception, ((IEnumerable<KeyValuePair<string, object?>>)(object)state!).ToDictionary(pair => pair.Key, pair => pair.Value)));
    }
}
