using TomasAI.IFM.Framework.Storage;
using TomasAI.IFM.Shared.Storage;

namespace TomasAI.IFM.Application.Storage;
/// <summary>Combines the SystemAdmin repository with its read and write capabilities.</summary>
public interface ISystemAdminDbContext : IObjectRepository<SystemAdminDbContext>, ISystemAdminDbReadContext, ISystemAdminDbWriteContext
{
    /// <summary>Gets the read capability of this repository instance.</summary>
    ISystemAdminDbReadContext DbReader { get; }

    /// <summary>Gets the write capability of this repository instance.</summary>
    ISystemAdminDbWriteContext DbWriter { get; }
}
