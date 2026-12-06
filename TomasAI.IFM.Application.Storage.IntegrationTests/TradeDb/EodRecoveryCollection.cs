using TomasAI.IFM.Application.Storage.IntegrationTests.TradePlanDb;
using Xunit;

namespace TomasAI.IFM.Application.Storage.IntegrationTests.TradeDb;

// Recovery assertions must not consume queued work or reference facts from unrelated plan tests.
[CollectionDefinition("PostgreSQL automatic EOD recovery", DisableParallelization = true)]
public sealed class AutomaticEodRecoveryCollection : ICollectionFixture<PostgresTradePlanFixture>;
