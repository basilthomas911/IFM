using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
namespace Ifm.SnapshotFinancialAggregateAdapter;

/// <summary>Observes only the first actual resource-owner rejection, preserving the rejecting exception.</summary>
public static class FinancialResourceOwnerFenceDiagnostics
{
 public static Action Wrap(Action original,string mutableDirectory,Func<object> actualOwnerDiagnostics)
 {
  var first=0;
  return ()=>
  {
   try{original();}
   catch(Exception primary)
   {
    if(Interlocked.CompareExchange(ref first,1,0)==0)
    {
     try
     {
      var evidence=new{Contract="FinancialOriginalResourceOwnerFailure.v1",OriginalType=primary.GetType().FullName,OriginalMessage=Bound(primary.Message,2048),OriginalStack=Bound(primary.ToString(),8192),ActualOwner=actualOwnerDiagnostics(),OriginalExceptionRethrown=true,FinancialAuthorityInferred=false};
      WorkerV2Files.WriteImmutable(Path.Combine(mutableDirectory,"financial-resource-owner-first-failure.json"),evidence);
     }
     catch(Exception diagnostic)
     {
      primary.Data["FinancialOwnerFenceDiagnosticFailure"]=Bound(diagnostic.ToString(),2048);
      try{WorkerV2Files.WriteImmutable(Path.Combine(mutableDirectory,"financial-resource-owner-diagnostic-failed.json"),new{Contract="FinancialOriginalResourceOwnerDiagnosticFailure.v1",OriginalType=primary.GetType().FullName,OriginalMessage=Bound(primary.Message,2048),DiagnosticType=diagnostic.GetType().FullName,DiagnosticMessage=Bound(diagnostic.Message,2048),OriginalExceptionRethrown=true});}catch(Exception write){primary.Data["FinancialOwnerFenceDiagnosticWriteFailure"]=Bound(write.ToString(),2048);}
     }
    }
    throw;
   }
  };
 }
 static string Bound(string value,int maximum)=>value[..Math.Min(value.Length,maximum)];
}
