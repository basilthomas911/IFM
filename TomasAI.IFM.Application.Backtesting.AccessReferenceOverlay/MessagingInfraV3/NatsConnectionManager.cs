using TomasAI.IFM.Application.Backtesting.CaseAccess;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;

namespace TomasAI.IFM.Framework.Messaging.NatsJetStream;

/// <summary>
/// Owns the process-level NATS connection shared by publishers, subscribers, and JetStream contexts.
/// </summary>
/// <remarks>
/// NATS multiplexes subscriptions and publishers over one TCP connection. Keeping that connection at
/// application scope avoids repeated sockets, reconnect loops, reader/writer tasks, and protocol buffers.
/// </remarks>
public sealed class NatsConnectionManager : IAsyncDisposable
{
    /// <summary>Preserves the published parameterless/Activator contract and legacy reply behavior.</summary>
    public NatsConnectionManager():this(NatsRequestReplyMode.SharedInbox){}
    /// <summary>Selects only request/reply dispatch; server ownership and acknowledgement policies are unchanged.</summary>
    public NatsConnectionManager(NatsRequestReplyMode requestReplyMode)
    {
        if(!Enum.IsDefined(requestReplyMode))throw new ArgumentOutOfRangeException(nameof(requestReplyMode));
        RequestReplyMode=requestReplyMode;
    }
    /// <summary>Supplies authentication separately from the logged server URL for isolated application modes.</summary>
    public NatsConnectionManager(NatsRequestReplyMode requestReplyMode, NatsAuthOpts authOptions) : this(requestReplyMode)
    {
        _authOptions = authOptions ?? throw new ArgumentNullException(nameof(authOptions));
    }
    /// <summary>Preserves the normal manager's explicit transport-profile ABI; mandatory socket auditing still applies.</summary>
    public NatsConnectionManager(NatsRequestReplyMode requestReplyMode,NatsAuthOpts authOptions,
        Func<NatsOpts,NatsOpts> configureOptions):this(requestReplyMode,authOptions)
    {
        _configureOptions=configureOptions??throw new ArgumentNullException(nameof(configureOptions));
    }
    readonly Func<NatsOpts,NatsOpts>? _configureOptions;
    NatsOpts ConfigureOptions(NatsOpts options)=>NatsAuditSocketProfile.Apply(_configureOptions is null?options:
        _configureOptions(options)??throw new InvalidOperationException("NATS.TRANSPORT_PROFILE_NULL_OPTIONS"));
    readonly NatsAuthOpts? _authOptions;
    public NatsRequestReplyMode RequestReplyMode{get;}
    /// <summary>Nonsecret identity of the actual shared connection, for destination ownership admission.</summary>
    public string? AuthenticationPrincipal => _authOptions?.Username;
    public string? BoundEndpoint => Volatile.Read(ref _url);
    /// <summary>Creates an independently owned, unconnected data-plane client with the same authentication policy.</summary>
    public NatsClient CreatePublicationClient(string url,string name)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        NormalEffectAccess.Require("nats-application",AuditRoute(url),"connect");
        return new NatsClient(ConfigureOptions(new NatsOpts {Url=url,Name=name,AuthOpts=_authOptions??new NatsAuthOpts(),
            RequestReplyMode=RequestReplyMode,DrainSubscriptionsOnDispose=false}));
    }
    readonly SemaphoreSlim _gate = new(1, 1);
    NatsClient? _client;
    INatsJSContext? _jetStream;
    string? _url;
    int _disposeState;
    bool _disposed;

    /// <summary>Checks the connection actually used by the pipeline without creating a replacement.</summary>
    public async ValueTask<TimeSpan?> ProbeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var client = Volatile.Read(ref _client);
        if (client is null) return null;
        return await client.PingAsync(cancellationToken).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1054", Justification = "Preserve the published interface/configuration contract used by actor callers, named arguments, and serialized settings.")]
    public async ValueTask<NatsClient> GetClientAsync(string url, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _client) is { } existing)
        {
            EnsureSameUrl(url);
            return existing;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is not null)
            {
                EnsureSameUrl(url);
                return _client;
            }

            var options = new NatsOpts
            {
                Url = url,
                AuthOpts = _authOptions ?? new NatsAuthOpts(),
                Name = "TomasAI.IFM",
                RequestReplyMode = RequestReplyMode,
                RequestTimeout = TimeSpan.FromMinutes(2),
                CommandTimeout = TimeSpan.FromMinutes(2),
                DrainSubscriptionsOnDispose = true,
                ConsumerDrainOnDisposeTimeout = TimeSpan.FromSeconds(30)
            };
            options=ConfigureOptions(options);
            var client = new NatsClient(options);
            try
            {
                await NormalEffectAccess.RunAsync("nats-application",AuditRoute(url),"connect",()=>client.ConnectAsync().AsTask().WaitAsync(cancellationToken)).ConfigureAwait(false);
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            _url = url;
            Volatile.Write(ref _client, client);
            return client;
        }
        finally
        {
            _gate.Release();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1054", Justification = "Preserve the published interface/configuration contract used by actor callers, named arguments, and serialized settings.")]
    public async ValueTask<INatsJSContext> GetJetStreamContextAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _jetStream) is { } existing)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureSameUrl(url);
            return existing;
        }

        var client = await GetClientAsync(url, cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return _jetStream ??= client.CreateJetStreamContext();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
            return;
        Volatile.Write(ref _disposed, true);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _jetStream = null;
            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
                _client = null;
            }
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    string AuditRoute(string url)=>NormalEffectAccess.Active?url.TrimEnd('/')+"/"+AuthenticationPrincipal:"nats://inactive";
    void EnsureSameUrl(string url)
    {
        if (!string.Equals(_url, url, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The shared NATS connection is already bound to '{_url}' and cannot also connect to '{url}'.");
    }
}
