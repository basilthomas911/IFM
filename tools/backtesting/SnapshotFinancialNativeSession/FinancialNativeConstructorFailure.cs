using Ifm.SnapshotFinancialOwnedInvocation;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
namespace Ifm.SnapshotFinancialNativeSession;
public sealed record FinancialNativeConstructorFailure(int Version,string Contract,FinancialOwnedSubject Subject,string NativeMutableDirectory,bool NativeDirectoryExists,string OriginalTaskStatus,bool OriginalTaskCompleted,bool OriginalTaskFaulted,string? OriginalConstructorException,string WaitFailure,bool CallerCancellationRequested,bool AdmissionCancellationRequested,SupervisionSnapshot Supervision)
{
 public static FinancialNativeConstructorFailure Capture(FinancialOwnedSubject subject,string mutable,Task? original,Exception waitFailure,bool callerCanceled,bool admissionCanceled,SupervisionSnapshot supervision)
 {string Limit(string x)=>x.Length>16384?x[..16384]:x;return new(1,"FinancialNativeConstructorFailure.v1",subject,mutable,Directory.Exists(mutable),original?.Status.ToString()??"NotCreated",original?.IsCompleted==true,original?.IsFaulted==true,original?.Exception is{} error?Limit(error.Flatten().ToString()):null,Limit(waitFailure.ToString()),callerCanceled,admissionCanceled,supervision);}
}
