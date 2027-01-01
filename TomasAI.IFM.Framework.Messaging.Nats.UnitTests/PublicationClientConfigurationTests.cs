using NATS.Client.Core;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;

namespace TomasAI.IFM.Framework.Messaging.Nats.UnitTests;

public sealed class PublicationClientConfigurationTests
{
    [Fact]
    public async Task Independent_publication_connection_preserves_authentication_without_connecting()
    {
        var auth=new NatsAuthOpts {Username="isolated-test",Password="test-only"};
        await using var manager=new NatsConnectionManager(NatsRequestReplyMode.Direct,auth);
        await using var first=manager.CreatePublicationClient("nats://127.0.0.1:1","publication-test");
        await using var second=manager.CreatePublicationClient("nats://127.0.0.1:1","publication-test");
        Assert.NotSame(first,second);
        Assert.Same(auth,first.Connection.Opts.AuthOpts);
        Assert.Equal(manager.RequestReplyMode,first.Connection.Opts.RequestReplyMode);
        Assert.False(first.Connection.Opts.DrainSubscriptionsOnDispose);
        Assert.Null(await manager.ProbeAsync());
    }
}
