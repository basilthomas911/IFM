using System.Reflection;

namespace TomasAI.IFM.Domain.SystemAdmin.Backtesting;

/// <summary>Explicitly selected by the Backtesting control host; excluded from ordinary domain-assembly discovery.</summary>
public static class SystemAdminBacktestingActorAssembly
{
    public static Assembly Current { get; } = typeof(SystemAdminBacktestingActorAssembly).Assembly;
}
