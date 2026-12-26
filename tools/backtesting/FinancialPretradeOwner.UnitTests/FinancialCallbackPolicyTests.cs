using Ifm.FinancialPretradeOwner;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
using TomasAI.IFM.Application.Backtesting.WorkerProtocol.V2;
using System.Net.Sockets;
using System.Reflection;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
public sealed class FinancialCallbackPolicyTests
{
 [Fact]public void Selected_actual_socket_parses_all_callback_PUB_HPUB_delivery_and_scoped_reply_operations()
 {
  // No Connect/Send/Receive is invoked. Exercise the selected immutable child module's
  // real parser and mandatory CaseAccess guard, not a duplicate protocol implementation.
  var outer=typeof(NatsAuditedSocketFactory);var connectionType=outer.GetNestedType("AuditedConnection",BindingFlags.NonPublic)!;
  var stateType=outer.GetNestedType("WireState",BindingFlags.NonPublic)!;
  var outgoing=connectionType.GetMethod("Outgoing",BindingFlags.Instance|BindingFlags.NonPublic)!;
  var incoming=connectionType.GetMethod("Incoming",BindingFlags.Instance|BindingFlags.NonPublic)!;
  var installed=typeof(NormalEffectAccess).GetField("installed",BindingFlags.Static|BindingFlags.NonPublic)!;
  Assert.Null(installed.GetValue(null));var run=Guid.NewGuid();var inbox="_INBOX.IFM_FINANCIAL."+run.ToString("N")+".1";
  var scope=new FinancialBrokerCallbackScope(Account,701,1);var current=FinancialBrokerCallbackRoster.Build(scope);
  Assert.Equal(24,current.Length);Assert.Equal(8,current.Select(x=>x.Pattern).Distinct().Count());
  var subjects=current.Select(x=>x.Pattern.Replace("*","42",StringComparison.Ordinal)).Distinct().ToArray();
  CaseAccessSession Open(bool oldRequestOnly=false)=>new(new(1,new(run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:current.Where(x=>!oldRequestOnly||!(x.Operation=="publish"&&x.Pattern.StartsWith("Command.",StringComparison.Ordinal))).Select(x=>new CaseAccessNatsRule(Route,x.Operation,x.Pattern)).Concat(new[]{"subscribe","deliver","reply","publish"}.Select(op=>new CaseAccessNatsRule(Route,op,inbox+".>"))).ToArray()),()=>{});
  void With(CaseAccessSession access,Action<object> body)
  {
   using(access)using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp))
   {
    var connection=Activator.CreateInstance(connectionType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[socket,new NatsAuditSocketIdentity("unitserver","original-private-runtime","unitaccount",inbox),Route],null)!;
    connectionType.GetField("authenticatedInfo",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(connection,true);
    NormalEffectAccess.Install(access);try{body(connection);}finally{installed.SetValue(null,null);}
   }
  }
  void Out(object c,string line)=>outgoing.Invoke(c,[line.Split(' '),Activator.CreateInstance(stateType,true)!,true]);
  void In(object c,string line)=>incoming.Invoke(c,[line.Split(' '),Activator.CreateInstance(stateType,true)!]);
  With(Open(),c=>
  {
   foreach(var subject in subjects)
   {
    if(subject.StartsWith("Command.",StringComparison.Ordinal))NormalEffectAccess.RequireNats(Route,"request",subject);
    Out(c,"PUB "+subject+" "+inbox+".request1 0");
    Out(c,"HPUB "+subject+" "+inbox+".request2 12 12");
    In(c,"MSG "+subject+" 1 0");
    if(subject.StartsWith("Event.",StringComparison.Ordinal))NormalEffectAccess.RequireNats(Route,"stream-subject",subject);
   }
   Out(c,"SUB "+inbox+".* 2");Out(c,"PUB "+inbox+".request1 0");In(c,"MSG "+inbox+".request1 2 0");
  });
  // Reproduce v7 exactly: high-level request passes, selected wire PUB is denied.
  With(Open(true),c=>{var subject=subjects.First(x=>x.StartsWith("Command.",StringComparison.Ordinal));NormalEffectAccess.RequireNats(Route,"request",subject);Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.IsType<CaseAccessException>(Assert.Throws<TargetInvocationException>(()=>Out(c,"PUB "+subject+" 0")).InnerException).Code);});
  foreach(var subject in new[]{"Command.BrokerAccountCommand.RecordBrokerAccountSnapshot.OtherAccount","Function.BrokerAccountCommand.RecordBrokerAccountSnapshot."+Account,"Command.OtherActor.RecordBrokerAccountSnapshot."+Account,"Command.BrokerAccountCommand.SetManualTradingHold."+Account,"Command.EsDailyTradeExecutionCommand.SubmitEsDailyTrade."+Account,"Command.BrokerOrderCommand.RecordBrokerOrderObservation.999.1.42.42.42","Command.BrokerOrderCommand.DispatchBrokerOrder.701.1.42.42.42","Command.BrokerOrderCommand.RecordBrokerOrderObservation.701.1.42.42.42.extra","_INBOX.IFM_FINANCIAL.foreign.1.request"})
   foreach(var verb in new[]{"PUB","HPUB"})With(Open(),c=>Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.IsType<CaseAccessException>(Assert.Throws<TargetInvocationException>(()=>Out(c,verb+" "+subject+(verb=="PUB"?" 0":" 12 12"))).InnerException).Code));
 }
 [Fact]public void Full_selected_compiled_roster_contains_exact_callbacks_without_old_broad_callback_entries()
 {
  var root=new DirectoryInfo(AppContext.BaseDirectory);while(root is not null&&!Directory.Exists(Path.Combine(root.FullName,"tools/backtesting")))root=root.Parent;
  var path=Path.Combine(root!.FullName,".artifacts/financial-current-workflow-v6/child/child-package.json");var bytes=File.ReadAllBytes(path);var run=Guid.NewGuid();
  var rules=CompiledFinancialRoster.Build(new(path,bytes.Length,WorkerV2Files.Hash(bytes)),Route,run,1,new(Account,701,1));
  CaseAccessSession Open()=>new(new(1,new(run,1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:rules),()=>{});
  using(var actual=Open()){actual.RequireNats(Route,"request","Command.BrokerAccountCommand.RecordBrokerAccountSnapshot."+Account);actual.RequireNats(Route,"publish","Event.BrokerAccountOutcomeEvent.BrokerAccountSnapshotRecordedComplete."+Account);}
  foreach(var subject in new[]{"Command.BrokerAccountCommand.RecordBrokerAccountSnapshot.OtherAccount","Function.BrokerAccountCommand.RecordBrokerAccountSnapshot."+Account,"Command.BrokerAccountCommand.SetManualTradingHold."+Account}){using var denied=Open();Assert.Throws<CaseAccessException>(()=>denied.RequireNats(Route,"request",subject));}
  Assert.DoesNotContain(rules,r=>r.Pattern.StartsWith("Command.BrokerAccountCommand.",StringComparison.Ordinal)&&r.Pattern.Contains('>'));
  Assert.Contains(rules,r=>r.Pattern=="_INBOX.IFM_FINANCIAL."+run.ToString("N")+".1.>");Assert.Contains(rules,r=>r.Pattern.Contains("BrokerAccountEventProjector",StringComparison.Ordinal));
 }
 const string Route="nats://127.0.0.1:14222/original-private-runtime";
 const string Account="IFM-BACKTEST-ESDAILY-QUALIFICATION";
 static CaseAccessSession Access()
 {
  var scope=new FinancialBrokerCallbackScope(Account,701,1);var rules=FinancialBrokerCallbackRoster.Build(scope).Select(r=>new CaseAccessNatsRule(Route,r.Operation,r.Pattern)).ToArray();
  return new(new(1,new(Guid.NewGuid(),1,1,new('a',64),new('b',64)),[new("nats-application","connect",Route)],NatsRules:rules),()=>{});
 }
 [Theory]
 [InlineData("request","Command.BrokerAccountCommand.RecordBrokerAccountSnapshot.")]
 [InlineData("deliver","Command.BrokerAccountCommand.RecordBrokerAccountSnapshot.")]
 [InlineData("publish","Event.BrokerAccountEvent.BrokerAccountSnapshotObserved.")]
 [InlineData("publish","Event.BrokerAccountEvent.BrokerAccountOperationApplied.")]
 [InlineData("publish","Event.BrokerAccountOutcomeEvent.BrokerAccountSnapshotRecordedComplete.")]
 [InlineData("publish","Event.BrokerAccountOutcomeEvent.BrokerAccountSnapshotRecordedFail.")]
 public void Actual_normal_account_callback_subjects_are_declared_at_the_exact_account(string operation,string prefix)
 {using var access=Access();access.RequireNats(Route,operation,prefix+Account);Assert.False(access.Snapshot().Faulted);}
 [Theory]
 [InlineData("Command.BrokerAccountCommand.RecordBrokerAccountSnapshot.OtherAccount")]
 [InlineData("Function.BrokerAccountCommand.RecordBrokerAccountSnapshot.IFM-BACKTEST-ESDAILY-QUALIFICATION")]
 [InlineData("Command.OtherActor.RecordBrokerAccountSnapshot.IFM-BACKTEST-ESDAILY-QUALIFICATION")]
 [InlineData("Command.BrokerAccountCommand.SetManualTradingHold.IFM-BACKTEST-ESDAILY-QUALIFICATION")]
 [InlineData("Command.EsDailyTradeExecutionCommand.SubmitEsDailyTrade.IFM-BACKTEST-ESDAILY-QUALIFICATION")]
 public void Foreign_account_actor_namespace_or_unrelated_financial_command_is_rejected(string subject)
 {using var access=Access();Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,"request",subject)).Code);Assert.True(access.Snapshot().Faulted);}
 [Fact]public void Classic_order_callback_is_limited_to_original_portfolio_fund_and_recording_operation()
 {
  var entity="701.1.42."+Guid.NewGuid().ToString("N")+"."+Guid.NewGuid().ToString("N");using(var access=Access()){access.RequireNats(Route,"request","Command.BrokerOrderCommand.RecordBrokerOrderObservation."+entity);access.RequireNats(Route,"publish","Event.BrokerOrderEvent.BrokerOrderChanged."+entity);}
  foreach(var subject in new[]{"Command.BrokerOrderCommand.RecordBrokerOrderObservation."+entity.Replace("701.1.","999.1."),"Command.BrokerOrderCommand.DispatchBrokerOrder."+entity}){using var denied=Access();Assert.Throws<CaseAccessException>(()=>denied.RequireNats(Route,"request",subject));}
 }
 [Fact]public void Original_private_route_is_required_and_error_publication_cannot_reopen_faulted_admission()
 {
  using(var foreign=Access())Assert.Throws<CaseAccessException>(()=>foreign.RequireNats(Route+"-other","request","Command.BrokerAccountCommand.RecordBrokerAccountSnapshot."+Account));
  using var access=Access();Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,"publish","Event.EventException.EventFail.none"));Assert.Equal("ACCESS.ADMISSION.CLOSED",Assert.Throws<CaseAccessException>(()=>access.RequireNats(Route,"request","Command.BrokerAccountCommand.RecordBrokerAccountSnapshot."+Account)).Code);
 }
}
