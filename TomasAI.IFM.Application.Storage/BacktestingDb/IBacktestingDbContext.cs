using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

/// <summary>Dedicated control-plane read and enlisted projection capabilities.</summary>
public interface IBacktestingDbContext : IObjectRepository<BacktestingDbContext>, IBacktestingDbReadContext, IBacktestingDbWriteContext
{
    /// <summary>Gets control-receipt reads.</summary>
    IBacktestingDbReadContext DbReader { get; }
    /// <summary>Gets enlisted control-receipt writes.</summary>
    IBacktestingDbWriteContext DbWriter { get; }
}
