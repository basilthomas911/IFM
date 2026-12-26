using Ifm.SnapshotNormalQualification;
using TomasAI.IFM.Application.Backtesting.CaseSupervision;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
public sealed class NormalTransportGuardTests
{
 internal static SupervisionProfile Resources()=>new(new string('a',64),"controlled",120,30,10,20,10,10,10,10,32,1048576,4,268435456,2,104857600,10485760,10485760,10485760,100,1048576,100,new(1,1,100,1000,2,2,100,200,1048576,65536),100,100);
 [Fact]public async Task BindingConstructionIsColdAndEndpointCannotDrift()
 {
  await using var manager=new NatsConnectionManager();
  var options=new NormalAuditNatsOptions("nats://127.0.0.1:14222",manager,TimeProvider.System,new(1,8,8,8,8,4),Resources());
  Assert.Null(manager.BoundEndpoint);Assert.Same(manager,options.ConnectionManager);
  Assert.Throws<InvalidOperationException>(()=>options.Url="nats://127.0.0.1:4222");
  Assert.Null(manager.BoundEndpoint);
 }
 [Theory][InlineData(0,8,8,8,8,4)][InlineData(5,8,8,8,8,4)][InlineData(4,9,8,8,8,4)][InlineData(1,8,33,8,8,4)][InlineData(1,8,8,33,8,4)][InlineData(1,8,8,8,9,4)][InlineData(1,8,8,8,8,9)]
 public void InvalidFiniteTransportConfigurationRejectsBeforeAnyNetwork(int count,int capacity,int subscriptions,int ack,int messages,int threshold)
 =>Assert.Throws<InvalidDataException>(()=>new NormalAuditTransportLimits(count,capacity,subscriptions,ack,messages,threshold).Validate(Resources()));
 [Fact]public async Task PublicNatsEndpointRejectsWithoutOpeningManager()
 {
  await using var manager=new NatsConnectionManager();
  Assert.Throws<InvalidDataException>(()=>new NormalAuditNatsOptions("nats://example.com:4222",manager,TimeProvider.System,new(1,8,8,8,8,4),Resources()));Assert.Null(manager.BoundEndpoint);
 }
}
