using TomasAI.IFM.Shared.Storage;
using TomasAI.IFM.Framework.Storage;

namespace TomasAI.IFM.Application.Storage.BacktestingDb;

internal readonly record struct BacktestingDbParameters(object?[] Values) : IBindValue
{
    public object Bind() => Values;
}
