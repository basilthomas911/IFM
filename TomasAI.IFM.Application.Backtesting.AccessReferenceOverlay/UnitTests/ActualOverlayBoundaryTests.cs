using Npgsql;
using NATS.Client.Core;
using TomasAI.IFM.Framework.Storage.Postgres;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.Application.Backtesting.CaseAccess;
public sealed class ActualOverlayBoundaryTests {
 [Fact] public async Task Actual_normal_provider_and_transport_deny_before_socket_and_reject_unknown_context(){
 var h=new string('a',64);var route="postgres://127.0.0.1:17499/probe/probe";
 var session=new CaseAccessSession(new(1,new(Guid.NewGuid(),1,1,h,h),[new("fixture","read","postgres://fixture")]),()=>{});NormalEffectAccess.Install(session);
 await using var db=new NpgsqlConnection("Host=127.0.0.1;Port=17499;Database=probe;Username=probe;Password=fixture;Pooling=false");
 var error=await Assert.ThrowsAsync<CaseAccessException>(()=>db.OpenInstrumentedAsync());Assert.Equal("ACCESS.UNDECLARED",error.Code);Assert.Equal(System.Data.ConnectionState.Closed,db.State);
 await using var nats=new NatsConnectionManager(NatsRequestReplyMode.SharedInbox,new NatsAuthOpts{Username="probe",Password="fixture"});
 var transport=await Assert.ThrowsAsync<CaseAccessException>(()=>nats.GetClientAsync("nats://127.0.0.1:17499").AsTask());Assert.Equal("ACCESS.UNDECLARED",transport.Code);Assert.Null(nats.BoundEndpoint);
 Assert.Throws<CaseAccessException>(()=>NatsAccessRoute.Of(new object()));
 Assert.False(session.Snapshot().CompleteNormalEffectCoverage);Assert.Equal(2,session.Snapshot().Counters.Sum(c=>c.Denied));
 }
}
