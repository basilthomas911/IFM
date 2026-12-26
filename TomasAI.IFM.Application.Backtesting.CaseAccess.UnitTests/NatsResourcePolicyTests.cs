using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class NatsResourcePolicyTests
{
 const string Route="nats://127.0.0.1:14222/run-principal";
 [Theory]
 [InlineData("Command.Portfolio.Submit.>","Command.Portfolio.Submit.101",true)]
 [InlineData("Command.Portfolio.Submit.>","Command.Portfolio.*.>",false)]
 [InlineData("Command.Portfolio.*.*","Command.Portfolio.*.*",true)]
 [InlineData("Command.Portfolio.*.*","Command.Portfolio.>",false)]
 [InlineData("_INBOX.current.>","_INBOX.foreign.123",false)]
 [InlineData("$JS.ACK.current.consumer.>","$JS.ACK.foreign.consumer.1",false)]
 public void Requested_subject_scope_cannot_exceed_declared_normal_route(string pattern,string resource,bool accepted)
 {
  using var session=Create([new(Route,"subscribe",pattern)]);
  if(accepted){session.RequireNats(Route,"subscribe",resource);Assert.Contains(session.Snapshot().OriginalReceipts,r=>r.OriginalResource==resource);}
  else Assert.Equal("ACCESS.NATS.UNDECLARED_RESOURCE",Assert.Throws<CaseAccessException>(()=>session.RequireNats(Route,"subscribe",resource)).Code);
 }
 [Fact] public void Missing_nats_rules_and_foreign_account_deny_even_with_a_declared_account_connection()
 {
  using var missing=Create(null);Assert.Throws<CaseAccessException>(()=>missing.RequireNats(Route,"publish","Command.Portfolio.Submit.101"));
  using var exact=Create([new(Route,"publish","Command.Portfolio.Submit.>")]);
  Assert.Throws<CaseAccessException>(()=>exact.RequireNats(Route+"-foreign","publish","Command.Portfolio.Submit.101"));
 }
 [Fact] public void Broad_leading_wildcard_is_not_a_normal_compiled_route()
 {Assert.Throws<CaseAccessException>(()=>Create([new(Route,"publish",">")]));}
 [Theory]
 [InlineData("event-actor","Event.Known.Created.>","deliver","Realtime.Known.Created.1",true)]
 [InlineData("event-actor","Event.Known.Created.>","publish","Notify.Unknown.Created.1",false)]
 [InlineData("event-actor","Event.Known.Created.>","publish","Command.Known.Created.1",false)]
 [InlineData("command-actor","Command.Known.Submit.>","request","Function.Known.Submit.1",true)]
 [InlineData("command-actor","Command.Known.Submit.>","subscribe","Command.Known.Submit.1",false)]
 [InlineData("queue-subject","Queue.Exact","deliver","Queue.Exact",true)]
 [InlineData("stream","Exact","stream-read","Exact",true)]
 [InlineData("stream","Exact","publish","Exact",false)]
 [InlineData("consumer","Exact.Worker","ack","Exact.Worker",true)]
 public void Closed_normal_role_aliases_preserve_finite_resource_and_actual_operation(string alias,string pattern,string operation,string resource,bool allowed)
 {using var session=Create([new(Route,alias,pattern)]);if(allowed)session.RequireNats(Route,operation,resource);else Assert.Throws<CaseAccessException>(()=>session.RequireNats(Route,operation,resource));}
 static CaseAccessSession Create(CaseAccessNatsRule[]? rules)=>new(new(1,new(Guid.NewGuid(),1,1,new string('a',64),new string('b',64)),[new("nats-application","connect",Route)],NatsRules:rules),()=>{});
}
