using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialNativeSession;
public static class FinancialNativeWorkingDirectory
{
 public static string Prepare(string root,string requested){var path=WorkerV2Files.Within(root,requested);WorkerV2Files.RequireSafePath(path);NormalDirectoryEffects.CreateDirectory(path);WorkerV2Files.RequireSafePath(path);return path;}
}
