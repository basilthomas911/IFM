using System.Security.Cryptography;
using System.Text.Json;
using TomasAI.IFM.Application.Backtesting.MarketData;
using TomasAI.IFM.Application.Backtesting.Replay;
using TomasAI.IFM.Domain.MarketData.Shared.DownloadLog;
using TomasAI.IFM.Domain.MarketData.Shared.ServiceApi;
using TomasAI.IFM.Shared.EventModelActor.Contracts;
using TomasAI.IFM.Shared.EventSourcing;

/// <summary>Only verifies original event bytes and their point-in-time evidence.
/// Deliberately cannot acknowledge an actor mutation or download-log commit.</summary>
internal static class CalendarArchiveProbe
{
    sealed class NoActorMutations : IActorService, IDownloadLogCommandApi
    {
        public ValueTask<ServiceResult<Guid>> SendAsync<T, TId>(T command, TId id) where T : class, ICommand<TId> where TId : IActorEntityId => throw new InvalidOperationException("Read-only archive verification");
        public ValueTask<ServiceResult<T>> RequestAsync<T, TQuery>(TQuery query) where TQuery : class, IQuery<T> where T : class => throw new InvalidOperationException("Read-only archive verification");
        public ValueTask<ServiceResult<Guid>> RequestAsync<T, TId>(T command) where T : class, ICommand<TId> where TId : IActorEntityId => throw new InvalidOperationException("Read-only archive verification");
        public ValueTask<ServiceResult<GuidResult>> RecordAsync(MarketDataDownloadOutcome outcome, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Read-only archive verification");
    }
    public static async Task<int> RunAsync(string sourcePath, string reportPath)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var bytes = await File.ReadAllBytesAsync(sourcePath, deadline.Token);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var source = JsonDocument.Parse(bytes);
        var asOf = source.RootElement.GetProperty("AsOfUtc").GetDateTimeOffset();
        var clock = new ReplayTimeProvider(asOf, new(Guid.NewGuid(), 1));
        var readOnly = new NoActorMutations();
        try
        {
            var archive = await ReplayEconomicCalendarImport.OpenAsync(sourcePath, bytes.Length, hash, clock, readOnly, readOnly, deadline.Token);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { Status = "Passed", SourceSha256 = hash,
                archive.AsOfUtc, archive.Evidence, Qualification = "Original accepted event and point-in-time validation only; no actor import, financial record, provider request or order." }, new JsonSerializerOptions { WriteIndented = true }), deadline.Token);
            return 0;
        }
        catch (Exception exception)
        {
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { Status = "Failed", SourceSha256 = hash,
                Error = exception.ToString() }, new JsonSerializerOptions { WriteIndented = true }), CancellationToken.None);
            return 1;
        }
    }
}
