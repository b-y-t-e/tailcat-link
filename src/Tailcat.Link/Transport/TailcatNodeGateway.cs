// Copyright (c) Andrzej Ból and contributors
// SPDX-License-Identifier: BSD-3-Clause

using System.Net;
using Tailcat.Keys;
using Tailcat.Net;
using Tailcat.Tailcfg;

namespace Tailcat.Link.Transport;

/// <summary>
/// The gateway every application outside a test uses: a real
/// <see cref="TailcatNode"/> on the relays the DERP map names — tailcat's
/// public one unless <see cref="DerpMap"/> or <see cref="DerpMapOptions"/>
/// says otherwise.
/// </summary>
public sealed class TailcatNodeGatewayFactory : INodeGatewayFactory
{
    /// <summary>How long a session handshake may take before it is given up on.</summary>
    /// <remarks>
    /// Generous by default: the two machines meet through a shared public
    /// relay, and a loaded one takes its time. Giving up early only means
    /// starting over, which is slower still.
    /// </remarks>
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Where the node reports what it is doing. Nothing, by default.</summary>
    public ITailcatObserver Observer { get; init; } = NullTailcatObserver.Instance;

    /// <summary>
    /// What this machine offers a peer, best first. Null works it out from the
    /// platform, which is what almost every application wants.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Naming <see cref="PeerTransport.Relay1"/> alone is how a machine that
    /// has QUIC is made to behave like one that has not — a browser, or
    /// Windows 10 — which is the only way to reproduce a relayed-only problem
    /// on the machine you have. It is also how an operator keeps a link on the
    /// relay for good, at the cost of every direct path.
    /// </para>
    /// <para>
    /// This is a property of the gateway rather than of
    /// <see cref="LinkOptions"/> because a caller who supplied a gateway of
    /// their own would find such an option quietly doing nothing. Asking for
    /// <see cref="PeerTransport.Quic"/> where the platform has none is refused
    /// when the node is built, rather than dropped in silence.
    /// </para>
    /// </remarks>
    public IReadOnlyList<PeerTransport>? Transports { get; init; }

    /// <summary>
    /// The relays to use instead of fetching a map: every region a peer may
    /// listen in, not only this machine's own. Null fetches the map from
    /// <see cref="DerpMapOptions"/>.
    /// </summary>
    /// <remarks>
    /// Every machine that is to reach this one must use the same map. An
    /// address is a key and a region number, and an invitation code carries
    /// that number: read against a different map it names another relay, or
    /// none. A host also stores the region it chose and keeps it, so a map
    /// that renumbers or drops that region strands every peer already paired.
    /// </remarks>
    public DerpMap? DerpMap { get; init; }

    /// <summary>
    /// Where the DERP map is fetched from when <see cref="DerpMap"/> is null:
    /// <see cref="ExpandOptions.Url"/> names it, and the rest of the options
    /// say how it is cached and fetched. The same rule as for
    /// <see cref="DerpMap"/> applies — every machine must see the same map.
    /// </summary>
    public ExpandOptions DerpMapOptions { get; init; } = new();

    /// <summary>
    /// STUN servers this machine learns its public address from. Null uses
    /// those the DERP map names and falls back to public ones when they
    /// answer nothing.
    /// </summary>
    /// <remarks>
    /// Naming them is also how a machine on private relays is kept from
    /// asking anyone else: set, these are the only servers asked. Without a
    /// public address a machine advertises only its LAN addresses, so a peer
    /// on another network cannot punch a direct path to it and every session
    /// stays on the relay — slower, and silent about it.
    /// </remarks>
    public IReadOnlyList<IPEndPoint>? StunServers { get; init; }

    /// <inheritdoc/>
    public async Task<INodeGateway> CreateAsync(
        NodePrivate privateKey,
        int? homeRegionId,
        CancellationToken cancellationToken = default)
    {
        TailcatNode node = await TailcatNode.CreateAsync(
            new TailcatNodeOptions
            {
                PrivateKey = privateKey,
                HomeRegionId = homeRegionId,
                HandshakeTimeout = HandshakeTimeout,
                Observer = Observer,
                Transports = Transports,
                DerpMap = DerpMap,
                DerpMapOptions = DerpMapOptions,
                StunServers = StunServers,
            },
            cancellationToken).ConfigureAwait(false);
        return new TailcatNodeGateway(node);
    }
}

/// <summary>A gateway backed by one live node.</summary>
internal sealed class TailcatNodeGateway(TailcatNode node) : INodeGateway
{
    private readonly TailcatNode _node = node;
    private bool _disposed;

    public ConnBlob Address => _node.Address;

    public int HomeRegionId => _node.HomeRegionId;

    public async Task<ITailcatConnection> ConnectAsync(ConnBlob peer, CancellationToken cancellationToken = default) =>
        await _node.ConnectAsync(peer, cancellationToken).ConfigureAwait(false);

    public async Task<ITailcatConnection> AcceptAsync(CancellationToken cancellationToken = default) =>
        await _node.AcceptConnectionAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        await _node.DisposeAsync().ConfigureAwait(false);
    }
}
