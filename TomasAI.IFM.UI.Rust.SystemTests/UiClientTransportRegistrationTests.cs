using Microsoft.Extensions.Configuration;
using NATS.Client.Core;
using SimpleInjector;
using TomasAI.IFM.Framework.Messaging.NatsJetStream;
using TomasAI.IFM.UI.Net.Composition;

public sealed class UiClientTransportRegistrationTests
{
    [Fact]
    public async Task Shared_connection_registration_selects_the_legacy_constructor_and_reuses_one_manager()
    {
        await using var container = new Container();
        // This transport-only assertion does not activate unrelated presentation services.
        container.Options.EnableAutoVerification = false;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["AppSettings:NatsServerUri"] = "nats://127.0.0.1:1" }).Build();
        new UiClientServiceRegistration(container, configuration).Register();

        var manager = container.GetInstance<NatsConnectionManager>();
        Assert.Same(manager, container.GetInstance<NatsConnectionManager>());
        Assert.Equal(NatsRequestReplyMode.SharedInbox, manager.RequestReplyMode);
    }
}
