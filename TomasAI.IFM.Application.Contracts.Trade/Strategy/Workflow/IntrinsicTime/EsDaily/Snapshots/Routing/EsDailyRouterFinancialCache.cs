namespace TomasAI.IFM.Domain.Trade.Shared.Strategy.Workflow.IntrinsicTime.EsDaily.Snapshots.Routing;
public enum EsDailyFinancialPublicationResult { Published, Duplicate, Stale, ForeignBinding, Conflict, Invalid }
/// <summary>One explicitly bound publisher. Volatile reads; typed record comparison, without hashing or serialization.</summary>
public sealed class EsDailyRouterFinancialCache
{
 readonly object sync=new();readonly EsDailyRouterFinancialBinding binding;
 EsDailyRouterFinancialPublication? current;int conflicted;
 public EsDailyRouterFinancialCache(EsDailyRouterFinancialBinding binding)
 {
  if(!EsDailyStrategyRouter.ValidBinding(binding))throw new ArgumentException("Valid owner binding required.",nameof(binding));
  this.binding=binding;
 }
 public EsDailyRouterFinancialBinding Binding=>binding;
 public bool HasConflict=>Volatile.Read(ref conflicted)!=0;
 public EsDailyRouterFinancialPublication? Read()=>HasConflict?null:Volatile.Read(ref current);
 public EsDailyFinancialPublicationResult Publish(EsDailyRouterFinancialPublication value)
 {
  ArgumentNullException.ThrowIfNull(value);
  lock(sync)
  {
   if(value.Binding!=binding)return EsDailyFinancialPublicationResult.ForeignBinding;
   if(value.Revision<=0)return EsDailyFinancialPublicationResult.Invalid;
   var prior=current;
   if(prior is not null)
   {
    if(value.Revision<prior.Revision)return EsDailyFinancialPublicationResult.Stale;
    if(value.Revision==prior.Revision)
    {
     if(value==prior)return EsDailyFinancialPublicationResult.Duplicate;
     Volatile.Write(ref conflicted,1);return EsDailyFinancialPublicationResult.Conflict;
    }
   }
   Volatile.Write(ref current,value);Volatile.Write(ref conflicted,0);
   return EsDailyFinancialPublicationResult.Published;
  }
 }
}
