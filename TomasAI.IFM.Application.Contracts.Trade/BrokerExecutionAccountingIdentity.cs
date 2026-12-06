using System.Security.Cryptography;
using System.Text;

namespace TomasAI.IFM.Domain.Trade.Shared;

/// <summary>The existing ordinary/closing posting identity, shared for receipt lookup without ledger implementation dependencies.</summary>
public static class BrokerExecutionAccountingIdentity
{
    public static Guid OrdinaryPosting(OrderExecutionId execution) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes($"portfolio-accounting|{execution.Format()}"))[..16]);
    public static Guid AutomaticOpeningPosting(OrderExecutionId execution, string evidenceHash) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes($"strategy-accounting|{execution.Format()}|{evidenceHash}"))[..16]);
}
