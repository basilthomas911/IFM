using ISequenceIdDbContext = TomasAI.IFM.Shared.Identity.ISequenceIdDbContext;
using TomasAI.IFM.Application.Storage.ScheduledTaskDb;
using TomasAI.IFM.Application.Storage.ScheduledTaskDb.Schema;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb;
using TomasAI.IFM.Application.Storage.TradeTickQuoteDb.Schema;
using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Application.Storage.EventSourceDb;
using TomasAI.IFM.Application.Storage.SequenceIdDb;
using TomasAI.IFM.Application.Storage.MarketDataDb;
using TomasAI.IFM.Application.Storage.ReferenceDb;
using TomasAI.IFM.Application.Storage.SecuritiesDb;
using TomasAI.IFM.Application.Storage.TradeDb;
using TomasAI.IFM.Application.Storage.EventSourceDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataDb.Schema;
using TomasAI.IFM.Application.Storage.ReferenceDb.Schema;
using TomasAI.IFM.Application.Storage.SecuritiesDb.Schema;
using TomasAI.IFM.Application.Storage.SequenceIdDb.Schema;
using TomasAI.IFM.Application.Storage.TradeDb.Schema;
using TomasAI.IFM.Application.Storage.SystemAdminDb.Schema;
using TomasAI.IFM.Application.Storage.ConfigurationDb;
using TomasAI.IFM.Application.Storage.ConfigurationDb.Schema;
using TomasAI.IFM.Application.Storage.PortfolioDb;
using TomasAI.IFM.Application.Storage.PortfolioDb.Schema;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb;
using TomasAI.IFM.Application.Storage.MarketDataServiceDb.Schema;
using TomasAI.IFM.Application.Storage.TradePlanDb;
using TomasAI.IFM.Application.Storage.TradePlanDb.Schema;

using System.Reflection;
using System.Runtime.ExceptionServices;
using TomasAI.IFM.Application.Storage;
using TomasAI.IFM.Application.Backtesting.Replay;
using SequenceIdDb = TomasAI.IFM.Application.Storage.SequenceIdDb;

namespace TomasAI.IFM.Application.Backtesting.RunHost;

/// <summary>All database contexts remain the ordinary run-owned instances. Only the raw
/// futures read port is explicitly backed by authenticated applied source-file records.</summary>
public sealed class ReplayArchiveRawDbContextFactory(IDbContextFactory inner, Func<ReplayRawFuturesArchiveReader> source,
    Func<ITradeTickQuoteDbReadContext>? preparedReads = null) : IDbContextFactory
{
    readonly ITradeTickQuoteDbContext raw=ReplayArchiveRawTradeContext.Create(source,preparedReads);
    public IEventSourceActorDbContext ActorEventSourceDb => inner.ActorEventSourceDb;
    public SequenceIdDb.ISequenceIdDbContext SequenceIdDb => inner.SequenceIdDb;
    public IMarketDataDbContext MarketDataDb => inner.MarketDataDb;
    public ITradeTickQuoteDbContext TradeTickQuoteDb => raw;
    public IReferenceDbContext ReferenceDb => inner.ReferenceDb;
    public ISecuritiesDbContext SecuritiesDb => inner.SecuritiesDb;
    public ITradeDbContext TradeDb => inner.TradeDb;
    public ITradePlanDbContext TradePlanDb => inner.TradePlanDb;
    public ISystemAdminDbContext SystemAdminDb => inner.SystemAdminDb;
    public IConfigurationDbContext ConfigurationDb => inner.ConfigurationDb;
    public IPortfolioDbContext PortfolioDb => inner.PortfolioDb;
    public IMarketDataServiceDbContext MarketDataServiceDb => inner.MarketDataServiceDb;
    public IScheduledTaskDbContext ScheduledTaskDb => inner.ScheduledTaskDb;
    public ScheduledTaskSchemaDb ScheduledTaskSchema => inner.ScheduledTaskSchema;
    public EventSourceSchemaDb EventSourceSchema => inner.EventSourceSchema;
    public SequenceIdSchemaDb SequenceIdSchema => inner.SequenceIdSchema;
    public MarketDataSchemaDb MarketDataSchema => inner.MarketDataSchema;
    public TradeTickQuoteSchemaDb TradeTickQuoteSchema => throw new NotSupportedException("File replay has no Scylla schema owner.");
    public ReferenceSchemaDb ReferenceSchema => inner.ReferenceSchema;
    public SecuritiesSchemaDb SecuritiesSchema => inner.SecuritiesSchema;
    public TradeSchemaDb TradeSchema => inner.TradeSchema;
    public TradePlanSchemaDb TradePlanSchema => inner.TradePlanSchema;
    public SystemAdminSchemaDb SystemAdminSchema => inner.SystemAdminSchema;
    public ConfigurationSchemaDb ConfigurationSchema => inner.ConfigurationSchema;
    public PortfolioSchemaDb PortfolioSchema => inner.PortfolioSchema;
    public MarketDataServiceSchemaDb MarketDataServiceSchema => inner.MarketDataServiceSchema;
}

/// <summary>Uses the native applied prefix for replay warmup reads and an explicitly prepared file
/// reader for other futures reads. Unsupported routes never fall through to a database.</summary>
public class ReplayArchiveRawTradeContext : DispatchProxy
{
    Func<ReplayRawFuturesArchiveReader> source=null!;
    Func<ITradeTickQuoteDbReadContext>? preparedReads;
    ITradeTickQuoteDbContext self=null!;
    // Retained source compatibility for older isolated hosts. The original context is deliberately never evaluated.
    public static ITradeTickQuoteDbContext Create(Func<ITradeTickQuoteDbContext> original,Func<ReplayRawFuturesArchiveReader> reader)
        => Create(reader);
    public static ITradeTickQuoteDbContext Create(Func<ReplayRawFuturesArchiveReader> reader,
        Func<ITradeTickQuoteDbReadContext>? preparedReads = null)
    {
        var proxy=Create<ITradeTickQuoteDbContext,ReplayArchiveRawTradeContext>();
        var owner=(ReplayArchiveRawTradeContext)(object)proxy;owner.source=reader;owner.preparedReads=preparedReads;owner.self=proxy;return proxy;
    }
    protected override object? Invoke(MethodInfo? method,object?[]? arguments)
    {
        ArgumentNullException.ThrowIfNull(method);arguments??=[];
        if(method.Name=="get_DbReader")return self;
        if(method.Name=="get_SupportsRawFuturesTradeStreaming")return true;
        if(method.Name is "GetRawFuturesTradeWindowAsync" or "StreamRawFuturesTradeWindowAsync")
        {
            var reader=source();var contract=(string)arguments[0]!;var date=(DateOnly)arguments[1]!;
            var from=(TimeOnly)arguments[2]!;var through=(TimeOnly)arguments[3]!;var token=(CancellationToken)arguments[4]!;
            return method.Name=="GetRawFuturesTradeWindowAsync"?reader.ReadAsync(contract,date,from,through,token)
                :reader.StreamAsync(contract,date,from,through,token);
        }
        if(method.DeclaringType!=typeof(ITradeTickQuoteDbReadContext)
            &&method.DeclaringType!=typeof(IStreamingRawFuturesTradeReader))
            throw new NotSupportedException($"File replay does not expose raw database mutation/repository operation {method.Name}.");
        if(preparedReads is null)
            throw new NotSupportedException($"File replay requires a prepared file reader for {method.Name}; Scylla fallback is disabled.");
        try{return method.Invoke(preparedReads(),arguments);}
        catch(TargetInvocationException failure)when(failure.InnerException is not null)
        {ExceptionDispatchInfo.Capture(failure.InnerException).Throw();throw;}
    }
}
