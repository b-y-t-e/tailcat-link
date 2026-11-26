// Copyright (c) Andrzej Ból and contributors
// SPDX-License-Identifier: BSD-3-Clause

using System.Net;
using Tailcat.Keys;
using Tailcat.Link.Transport;
using Tailcat.Tailcfg;

namespace Tailcat.Link.Tests;

/// <summary>
/// An application on relays of its own reaches them only through the
/// factory, since the package does not expose the node it builds. An option
/// the factory accepted and failed to hand on would leave the machine on
/// tailcat's public relays, working and pointed at the wrong network — so
/// each test makes the node act on the option where nothing but that option
/// could explain what it did.
/// </summary>
public sealed class TailcatNodeGatewayFactoryTests
{
    [Fact]
    public async Task AGivenDerpMapIsUsedInsteadOfTheFetchedOne()
    {
        TailcatNodeGatewayFactory factory = new() { DerpMap = new DerpMap() };

        TailcatException error = await Assert.ThrowsAsync<TailcatException>(() =>
            factory.CreateAsync(NodePrivate.NewKey(), homeRegionId: null, TestContext.Current.CancellationToken));

        Assert.Contains("contains no regions", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGivenDerpMapIsWhereThePinnedRegionIsLookedUp()
    {
        TailcatNodeGatewayFactory factory = new()
        {
            DerpMap = new DerpMap
            {
                Regions = { [900] = new DerpRegion { RegionID = 900, Nodes = [new DerpNode { RegionID = 900, HostName = "relay.invalid" }] } },
            },
        };

        TailcatException error = await Assert.ThrowsAsync<TailcatException>(() =>
            factory.CreateAsync(NodePrivate.NewKey(), homeRegionId: 7, TestContext.Current.CancellationToken));

        Assert.Contains("no region 7", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDerpMapIsFetchedFromTheGivenOptions()
    {
        RecordingHandler handler = new();
        using HttpClient http = new(handler);
        TailcatNodeGatewayFactory factory = new()
        {
            DerpMapOptions = new ExpandOptions
            {
                Url = "https://relays.example.invalid/derpmap.json",
                HttpClient = http,
                Cache = new MemDerpMapCache(),
            },
        };

        await Assert.ThrowsAsync<TailcatException>(() =>
            factory.CreateAsync(NodePrivate.NewKey(), homeRegionId: null, TestContext.Current.CancellationToken));

        Assert.Equal(new Uri("https://relays.example.invalid/derpmap.json"), Assert.Single(handler.Requested));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri?> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
