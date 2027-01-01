using System.Collections.Concurrent;
using TomasAI.IFM.Domain.Trade.Shared;
using TomasAI.IFM.Domain.Trade.Shared.Order.Broker;
using TomasAI.IFM.Framework.Storage;

namespace TomasAI.IFM.Domain.Trade.Order.Broker.Query.Model;
/// <summary>Thread-safe immutable-value broker-order projection.</summary>
public sealed class BrokerOrderReadStore : IBrokerOrderReadStore
{
    readonly IDbConnectionScopeAccessor? scopes;
    readonly object scopeStateKey = new();
    readonly ConcurrentDictionary<BrokerOrderId, BrokerOrderDefinition> defaultOrders = [];
    public BrokerOrderReadStore() { }
    BrokerOrderReadStore(IDbConnectionScopeAccessor scopes) => this.scopes = scopes;
    /// <summary>Resident opt-in; preserves the sole normal public constructor and SimpleInjector activation.</summary>
    public static BrokerOrderReadStore CreateScoped(IDbConnectionScopeAccessor scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes); return new(scopes);
    }
    ConcurrentDictionary<BrokerOrderId, BrokerOrderDefinition> Orders => scopes is null ? defaultOrders :
        scopes.RequireCurrent().GetOrCreateState(scopeStateKey, static () => new ConcurrentDictionary<BrokerOrderId, BrokerOrderDefinition>());
    /// <inheritdoc/>
    public void Set(BrokerOrderDefinition value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Orders[value.Id] = value;
    }

    /// <inheritdoc/>
    public bool TryGet(BrokerOrderId id, out BrokerOrderDefinition value) => Orders.TryGetValue(id, out value!);
    /// <inheritdoc/>
    public BrokerOrderDefinition[] List(TradeOrderId tradeOrderId) => [..Orders.Values.Where(value => value.Id.Execution.TradeOrder == tradeOrderId).OrderBy(value => value.Id.Execution.ExecutionAttemptId).ThenBy(value => value.Id.ComponentId)];
}
