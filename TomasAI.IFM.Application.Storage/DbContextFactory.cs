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

namespace TomasAI.IFM.Application.Storage;

/// <summary>
/// DbContext factory constructor
/// </summary>
/// <param name="dbContextResolver"></param>
public class DbContextFactory(IDbContextResolver dbContextResolver,
    TradeTickQuoteDb.FileArchive.FileArchiveRawStore? fileRawStore = null) : IDbContextFactory
{
    readonly IDbContextResolver _dbContextResolver = dbContextResolver;

    // DbContext properties
    public IEventSourceActorDbContext ActorEventSourceDb =>
        (_dbContextResolver.Resolve<EventSourceActorDbContext>() as IEventSourceActorDbContext)!;
    /// <summary>Gets typed sequence reads and allocations from the existing repository instance.</summary>
    public SequenceIdDb.ISequenceIdDbContext SequenceIdDb => (SequenceIdDb.ISequenceIdDbContext)_dbContextResolver.Resolve<SequenceIdDbContext>();
    readonly ITradeTickQuoteDbContext? fileRawContext = fileRawStore?.CreateContext();
    public ITradeTickQuoteDbContext TradeTickQuoteDb => fileRawContext ??
        (_dbContextResolver.Resolve<TradeTickQuoteDbContext>() as ITradeTickQuoteDbContext)!;
    public TradeTickQuoteSchemaDb TradeTickQuoteSchema =>
        fileRawStore is not null ? throw new NotSupportedException("The ES file workload has no Scylla schema.") :
        (_dbContextResolver.Resolve<TradeTickQuoteSchemaDb>() as TradeTickQuoteSchemaDb)!;
    public IMarketDataDbContext MarketDataDb =>
        (_dbContextResolver.Resolve<MarketDataDbContext>() as IMarketDataDbContext)!;
    public IReferenceDbContext ReferenceDb => _dbContextResolver.Resolve<ReferenceDbContext>() as IReferenceDbContext;
    public ISecuritiesDbContext SecuritiesDb => _dbContextResolver.Resolve<SecuritiesDbContext>() as ISecuritiesDbContext;
    public ITradeDbContext TradeDb => _dbContextResolver.Resolve<TradeDbContext>() as ITradeDbContext;
    public ITradePlanDbContext TradePlanDb => (_dbContextResolver.Resolve<TradePlanDbContext>() as ITradePlanDbContext)!;
    public ISystemAdminDbContext SystemAdminDb => _dbContextResolver.Resolve<SystemAdminDbContext>() as ISystemAdminDbContext;
    public IConfigurationDbContext ConfigurationDb => _dbContextResolver.Resolve<ConfigurationDbContext>() as IConfigurationDbContext;
    public IPortfolioDbContext PortfolioDb => (_dbContextResolver.Resolve<PortfolioDbContext>() as IPortfolioDbContext)!;
    public IScheduledTaskDbContext ScheduledTaskDb => (_dbContextResolver.Resolve<ScheduledTaskDbContext>() as IScheduledTaskDbContext)!;
    public ScheduledTaskSchemaDb ScheduledTaskSchema => (_dbContextResolver.Resolve<ScheduledTaskSchemaDb>() as ScheduledTaskSchemaDb)!;
    public IMarketDataServiceDbContext MarketDataServiceDb =>
        (_dbContextResolver.Resolve<MarketDataServiceDbContext>() as IMarketDataServiceDbContext)!;

    public EventSourceSchemaDb EventSourceSchema => (_dbContextResolver.Resolve<EventSourceSchemaDb>() as EventSourceSchemaDb)!;
    public SequenceIdSchemaDb SequenceIdSchema => (_dbContextResolver.Resolve<SequenceIdSchemaDb>() as SequenceIdSchemaDb)!;
    public MarketDataSchemaDb MarketDataSchema => (_dbContextResolver.Resolve<MarketDataSchemaDb>() as MarketDataSchemaDb)!;
    public ReferenceSchemaDb ReferenceSchema => (_dbContextResolver.Resolve<ReferenceSchemaDb>() as ReferenceSchemaDb)!;
    public SecuritiesSchemaDb SecuritiesSchema => (_dbContextResolver.Resolve<SecuritiesSchemaDb>() as SecuritiesSchemaDb)!;
    public TradeSchemaDb TradeSchema => (_dbContextResolver.Resolve<TradeSchemaDb>() as TradeSchemaDb)!;
    public TradePlanSchemaDb TradePlanSchema => (_dbContextResolver.Resolve<TradePlanSchemaDb>() as TradePlanSchemaDb)!;
    public SystemAdminSchemaDb SystemAdminSchema => (_dbContextResolver.Resolve<SystemAdminSchemaDb>() as SystemAdminSchemaDb)!;
    public ConfigurationSchemaDb ConfigurationSchema => (_dbContextResolver.Resolve<ConfigurationSchemaDb>() as ConfigurationSchemaDb)!;
    public PortfolioSchemaDb PortfolioSchema => (_dbContextResolver.Resolve<PortfolioSchemaDb>() as PortfolioSchemaDb)!;
    public MarketDataServiceSchemaDb MarketDataServiceSchema =>
        (_dbContextResolver.Resolve<MarketDataServiceSchemaDb>() as MarketDataServiceSchemaDb)!;

}
