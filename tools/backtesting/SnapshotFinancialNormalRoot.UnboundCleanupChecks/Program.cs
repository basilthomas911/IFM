using Ifm.SnapshotFinancialNormalRoot;
using TomasAI.IFM.Application.TradeBroker.Contracts;
using TomasAI.IFM.Framework.TradeBroker.InteractiveBrokers.Emulator.Engine;
using System.Text.Json;
var initial=new FinancialRawBrokerRead(new("OriginalOwnedAccount",0,1,0,false,DateTime.UnixEpoch),new("OriginalOwnedAccount","USD",100000m,100000m,true,true,1,DateTime.UnixEpoch,[]),null,new("OriginalOwnedAccount",null,0,1,0,false,0),new string('a',64));
var passed=new List<string>();
System.Reflection.MethodInfo? compiledGuard=null;Type? compiledRead=null;
if(args.Length==1){var context=new System.Runtime.Loader.AssemblyLoadContext("ActualV4CleanupGuard",false);context.Resolving+=(load,name)=>System.Reflection.Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory,name.Name+".dll"));var assembly=context.LoadFromAssemblyPath(Path.GetFullPath(args[0]));compiledGuard=assembly.GetType("Ifm.SnapshotFinancialNormalRoot.FinancialPartialCleanupRules",true)!.GetMethod("RequireUnboundNoBook",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)??throw new Exception("Actual compiled cleanup guard missing");compiledRead=assembly.GetType("Ifm.SnapshotFinancialNormalRoot.FinancialRawBrokerRead",true)!;}
void Require(FinancialRawBrokerRead before,FinancialRawBrokerRead after,long rows,long claims,int orders,int accounts){
 if(compiledGuard is null){FinancialPartialCleanupRules.RequireUnboundNoBook(before,after,rows,claims,orders,accounts);return;}
 object Copy(FinancialRawBrokerRead x){var result=Activator.CreateInstance(compiledRead!,[x.Ownership,x.Account,x.Checkpoint,x.LedgerStatus,x.LedgerHash])!;compiledRead!.GetProperty("CommittedCheckpointHash")!.SetValue(result,x.CommittedCheckpointHash);return result;}
 try{compiledGuard.Invoke(null,[Copy(before),Copy(after),rows,claims,orders,accounts]);}catch(System.Reflection.TargetInvocationException e)when(e.InnerException is not null){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
}
void Good(string name,Action action){action();passed.Add(name);}
void Reject(string name,FinancialRawBrokerRead? changed=null,long rows=0,long claims=0,int orders=0,int accounts=0){try{Require(initial,changed??initial,rows,claims,orders,accounts);throw new Exception("Missing rejection: "+name);}catch(InvalidOperationException e)when(e.Message=="PRETRADE.PARTIAL.UNBOUND_OPENING_HAS_FINANCIAL_STATE"){passed.Add(name);}}
Good("Original unbound empty state permits read-only no-book cleanup",()=>Require(initial,initial,0,0,0,0));
Reject("Any financial rows retained",rows:1);Reject("Negative row count retained",rows:-1);Reject("Any claims retained",claims:1);Reject("Negative claims retained",claims:-1);
Reject("Unsettled order retained",orders:1);Reject("Unsettled account retained",accounts:1);Reject("Invalid callback count retained",orders:-1);
Reject("Active broker owner retained",initial with{Ownership=initial.Ownership with{ExclusiveOwnerActive=true}});
Reject("Nonzero owner epoch retained",initial with{Ownership=initial.Ownership with{OwnerEpoch=1}});
Reject("Nonzero commit retained",initial with{Ownership=initial.Ownership with{CommitRevision=1}});
Reject("Existing checkpoint retained",initial with{Checkpoint=new(100000m,0,1,[],[],[],[],[])});
Reject("Live hash drift retained",initial with{LedgerHash=new string('b',64)});
Reject("Committed hash drift retained",initial with{CommittedCheckpointHash=new string('b',64)});
Reject("Pending commit retained",initial with{LedgerStatus=initial.LedgerStatus with{PendingCommit=true}});
Reject("New generation retained",initial with{LedgerStatus=initial.LedgerStatus with{Generation=2}});
Reject("Nonzero broker sequence retained",initial with{LedgerStatus=initial.LedgerStatus with{Sequence=1}});
Reject("Receipts retained",initial with{LedgerStatus=initial.LedgerStatus with{ReceiptCount=1}});
Reject("Incomplete account retained",initial with{Account=initial.Account with{Complete=false}});
Reject("Position retained",initial with{Account=initial.Account with{Positions=[new("ES20261218",1,6000m)]}});
Reject("Cash changed retained",initial with{Account=initial.Account with{CashBalance=100001m,AvailableFunds=100001m}});
Reject("Funds encumbered retained",initial with{Account=initial.Account with{AvailableFunds=99999m}});
Console.WriteLine(JsonSerializer.Serialize(new{Schema="FinancialUnboundCleanupFocusedChecks.v1",Passed=true,Checks=passed.Count,Names=passed,FinancialExecution=false,DevelopmentStarted=false,Scope=compiledGuard is null?"Actual cleanup guard source with real broker DTOs":"Actual compiled current Root cleanup guard invoked with real broker DTOs",ActualCompiledModule=compiledGuard?.DeclaringType?.Assembly.Location}));


