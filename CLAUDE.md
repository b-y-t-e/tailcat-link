# CLAUDE.md

Guidance for Claude Code when working in this repository.

## What this is

A .NET 10 port of the parts of [tailscale/tailcat](https://github.com/tailscale/tailcat)
that tailcat implements itself, plus a networking layer (`Tailcat.Net`) that
does the *job* of Tailscale's data plane — meet at a relay, punch a direct
path, carry reliable streams — over QUIC rather than WireGuard.

The Go source it was ported from is cloned at `D:\work\sources\tailcat`.
Read it before changing anything that claims to mirror Go behaviour.

## Commands

```bash
dotnet build
dotnet test                       # unit tests only
TAILCAT_LIVE_TESTS=1 dotnet test  # also end-to-end tests over public DERP relays

# The two-machine demo (see docs/internals.md). "connect" runs the interactive side,
# "ping" the one that only measures, "host" runs a Tailcat.Link pairing —
# which is what the browser client joins:
dotnet run --project src/Tailcat.Demo -- listen [--relay-only]
dotnet run --project src/Tailcat.Demo -- connect <address>
dotnet run --project src/Tailcat.Demo -- ping <address>
dotnet run --project src/Tailcat.Demo -- host [--forget]
dotnet run --project src/Tailcat.Demo -- join [<code>] [--forget]

# Diagnosing a direct path that will not form. natcheck classifies this
# machine's NAT; punch is bare UDP with none of this library involved, which
# is what separates "the networks cannot" from "the code does not".
dotnet run --project src/Tailcat.Demo -- natcheck
dotnet run --project src/Tailcat.Demo -- punch [ip:port]

# The browser client (clients/browser), offline and then against a host:
npm --prefix clients/browser ci
npm --prefix clients/browser test
npm --prefix clients/browser run interop -- <invitation-code>

# The JavaScript host (clients/browser-host), built on the client's modules:
npm --prefix clients/browser-host ci        # after clients/browser's
npm --prefix clients/browser-host test
npm --prefix clients/browser-host run live -- --self   # hosts and joins itself over a real relay
npm --prefix clients/browser-host run live             # hosts; then tailcat-demo join <code>

# Every pairing of the .NET and JavaScript ends on real machines, networks and
# a phone: not CI, see tools/field-test/README.md and RESULTS.md (the last run)
node tools/field-test/host.mjs                  # JavaScript host, real WebRTC
dotnet run --project src/Tailcat.Demo -- field-host | field-join <code>

dotnet pack -c Release -o artifacts   # builds the four published packages
python Deploy/publish.py --dry-run    # everything a release does but the push
```

The build must stay at **zero warnings**. Analyzers are on via
`Directory.Build.props`; when one fires, fix it or suppress it *locally* with
a written justification — never blanket-disable a rule. CI builds with
`-warnaserror`, so a warning is a failed build, not a note in the log.

**Check Release, not just Debug.** Some analyzers only run there — CA2022, an
unchecked `Stream.ReadAsync` result, passed every Debug build and stopped a
release. `dotnet build -c Release -warnaserror` is what CI and
`Deploy/publish.py` do.

Package versions are central (`Directory.Packages.props`): a `PackageReference`
here carries no `Version`. Restore is pinned to nuget.org by `NuGet.config`,
which central package management requires and which keeps the build from
depending on whatever feeds a machine happens to have.

## Layers

```
Tailcat        wire format (ConnBlob/CBOR), keys, DERP map fetching, proxying
Tailcat.Derp   DERP relay client: framing, TLS, reconnection, region pool
Tailcat.Net    sessions: STUN, sealed control messages, path selection, QUIC
Tailcat.Link   the durable, paired link on top: stored identity, reconnection,
               requests, channels, transfers, and a host that holds several peers
Tailcat.Link.Json  typed requests over System.Text.Json, as its own package
Tailcat.Link.Extensions.DependencyInjection  the host with the app's lifetime
Tailcat.Cli    the pure logic from cmd/tailcat
Tailcat.WebDemo  the webdemo package
Tailcat.Demo   tailcat-demo, for verifying a link between two machines

clients/browser  the JavaScript client: the same link, in a page
clients/browser-host  the JavaScript host: publishes a code, admits who joins
```

`clients/browser` has no place in the solution — it is JavaScript — and CI
runs its own tests in a job of their own. Its modules mirror the .NET ones one for one
(`link.js` ↔ `DurableLink.cs`, `relay1.js` ↔ `Relay1*.cs`, and so on), which
is the only thing keeping two implementations of one protocol in step: a
change on one side has an obvious place to land on the other. `npm --prefix
clients/browser test` runs its own unit tests offline; `npm --prefix
clients/browser run interop` checks the two against each other over a real
relay, against `tailcat-demo host`. The vectors in
`clients/browser/test/vectors/` are read by both sides, so the wire formats
cannot drift apart without a build failing: `relay1-records.json` covers the
transport (`Relay1VectorTests` is the .NET half) and `link-frames.json` what
`Tailcat.Link` writes on top of it — the hello, the channel frame, the
capability byte, both exchange headers, the offset and the blocks
(`LinkVectorTests`, and `link-frames.test.mjs`). Add to those files when you
change a format, and put the hex there rather than in a test of one side: two
literals that agree today are two literals, not a vector.

`clients/browser-host` is the hosting end, and is deliberately *not* a second
copy of the link: it imports the client's modules through
`@tailcat/link/internal/*`, and every paired machine is a `TailcatLink` made by
`TailcatLink._fromSource` with an `OfferedSessionSource` whose `pause` ends the
moment a session is handed in (the host-side rule in "A backoff belongs to the
end that dials"). What it adds is what only a host has: `relay-hub.js` answers
hellos — once per session, with the same key on a repeat, into the dialler's
region — `pairing-record.js` is `PairingRecord.cs`'s rules, and
`pairing-accept.js` the host half of the handshake. Change a pairing rule in
both places or in neither. Its tests stand a host and real `TailcatLink.join`
pages up on an in-memory relay through the `connectRelay` seam both packages
take.

## Publishing

**`Tailcat.Link` is the package that matters.** `Tailcat.Link.Json`,
`Tailcat.Link.Extensions.DependencyInjection` and `tests/Tailcat.TestSupport`
are published beside it and depend on it as a package dependency; a consumer
can ignore all three. Everything else has `IsPackable=false`
(the default, set in `Directory.Build.props`) and the assemblies of `Tailcat`,
`Tailcat.Derp` and `Tailcat.Net` ship *inside* the `Tailcat.Link` package,
bundled by the `IncludeReferencedProjectsInPackage` target in its csproj. Two
consequences worth remembering:

- The `ProjectReference` to `Tailcat.Net` is `PrivateAssets="all"`, so it does
  not become a nuspec dependency. That also stops it flowing transitively, so
  a test project that needs `Tailcat.Net` must reference it by name.
- Anything those projects pull from NuGet must be declared again as a
  `PackageReference` in `Tailcat.Link`, or a consumer restores a package whose
  bundled assemblies cannot load. CI packs and then actually consumes the
  package on every push, which is what catches this.

**A release is two commits and a tag.** The change goes in a commit of its
own (`feat:`/`fix:`), then `python Deploy/publish.py` bumps
`Directory.Build.props` and pushes, then that bump alone is committed as
`chore: <version>` and tagged on that commit with an annotated
`v<version>` (`git tag -a v0.5.11 -m "Tailcat.Link 0.5.11"`). Every version
commit since 0.2.0 has its tag; keep it so, because a tag is how a version
on nuget.org is traced back to the source it was built from.

Copyright headers are not decoration: files ported from Go (`src/Tailcat`,
`src/Tailcat.Cli`, `src/Tailcat.WebDemo` and their tests) carry Tailscale's
line, new files do not. `LICENSE` explains the split and ships in the package.

## Things that will bite you

These were each found the hard way; `docs/internals.md` explains them at
length. The README is for users and stays short and non-technical: what the
library is, roughly how the relays work, and examples that compile.

- **`SslStream` cannot talk to a DERP relay.** The relay appends a self-signed
  Ed25519 "meta certificate" to its chain and Schannel rejects the whole chain
  with `SEC_E_INVALID_TOKEN` before any callback runs. TLS goes through
  BouncyCastle, and certificate validation is ours to do.
- **BouncyCastle TLS must run in non-blocking mode.** Stream mode holds its
  lock across a blocking read, so a parked receive loop blocks every send
  behind it — measured as a 63-second stall.
- **A received datagram is borrowed, not owned.** One buffer is reused for
  every packet; anything outliving the call must copy.
- **QUIC opens streams lazily.** Until the opener writes, the peer never sees
  the stream. Tests where the listener speaks first will hang.
- **A node's address is key + home region**, not a bare key. Two nodes far
  apart choose different regions, and a bare key sends into the wrong one.
  This is why `Tailcat.Link` pins a host's region once and never re-measures:
  the invitation code already published must keep pointing at the machine.
- **A session is not always QUIC.** `relay1` carries one on the relay when an
  end cannot have QUIC — a browser has no UDP socket, and Windows 10 has no
  QUIC at all and used to refuse to start. It is chosen below `Tailcat.Link`,
  from a preference list in `PeerHello`, so nothing above ever sees it. Two
  consequences: a record is capped at 32256 bytes rather than DERP's 64 KiB,
  because a relay reached over a WebSocket closes a client that sends more
  than 32 KiB; and a dropped record ends the session outright, since there is
  no retransmission there. `docs/relay1.md` is the specification. Two rules
  keep that from ending sessions nothing dropped, and both did until the
  relay1 chaos test caught them: a counter, once sealed, is sent — the
  caller's cancellation is honoured only before it — because a record cancelled
  on its way out is a gap to the far end; and a record that will not open is
  ignored and reported (`ITailcatObserver.Relay1RecordsIgnored`), not fatal,
  because after a cut the resend brings the session before's records to the
  new one.
- **Two JavaScript ends may leave the relay, and it is still relay1.**
  `directPath` (on by default, off if either end says `false`) carries the session's
  records over a WebRTC data channel: `clients/browser/src/direct-path.js`,
  offered by the dialler and answered by `relay-hub.js`; *A direct path* in
  `docs/relay1.md` is the specification. It is a second path for the same
  sealed, counted records and not a transport — as a transport it would have
  cost a timeout on every connect that could not go direct, or a new session
  on every move, and a new session ends channels and streams. Four rules, each
  of which is the fix for something: the signalling is frames on stream 0,
  which both implementations have always dropped, so .NET ignores an offer;
  the host answers nothing there before `trust()`, because a session exists
  before pairing and the answer names its LAN addresses; an end setting a
  path up holds records that arrive ahead of their turn (4 MiB, 10 s), because
  the relay is slower than the channel and the move overtakes it; and a path
  that dies after ICE connected sends the session back to the relay, which
  needs to know what the channel delivered: each end says how far it read
  (`Received`, kind 4), keeps what it sent there until covered, resends the
  rest by the relay and says `Lost` (kind 5) there, because the far end's ICE
  took 20+ s to notice a path dead one way. Each end also pulses `alive` on
  the channel when idle 500 ms and leaves a path silent 2.5 s, once it has
  heard the far end pulse: ICE alone took ~10 s. A far end that never said
  `Received` still costs the session. The dialler backs off before offering
  again, across sessions, or a flaky path would be retried without end. An end that closes on
  purpose sends the text `leaving` on the channel first, so the other end
  does not report a path lost; ICE's state could not tell them apart on a real
  stack, though it did on `fake-rtc.mjs` — which now closes like a real one,
  ICE first and channels in order. Once direct, a
  session no longer ends with its relay connection (`#relayLost` in
  `session-source.js`, `#endSessions` in `relay-hub.js`): its records no
  longer cross it. The tests use `fake-rtc.mjs`; a real WebRTC
  stack is checked by hand.
- **There is one exchange, and no size limit.** `RequestAsync`, `NotifyAsync`
  and `SendAsync`, in bytes or as `LinkContent`, are all the `Exchange` frame
  (7) with different flags: content of any size in blocks, resumed in both
  directions from where each end got to, handled once. `docs/exchanges.md` is
  the specification. Nothing a paired peer sends is capped — reads allocate as
  bytes arrive, never as a length announces — and a machine with too little
  memory fails the way it fails. The one bounded read is the hello a host
  reads before it knows who is calling (`LinkProtocol.HelloFrameBytes`),
  because anyone on the relay can see a host's address. Everything about an
  exchange that outlives a session lives in `ExchangeRegistry`,
  `IncomingExchange` and `OutboundExchange` on the link, never in
  `LinkSession`.
- **Compatibility with 0.4 does not matter.** No 0.4 machine is in use; the
  library is still being tried out. Do not keep code, tests or wire formats
  alive for it, and do not let it constrain a design.
- **A machine says what it can take in its answer to a ping.** One byte,
  because every version answers a ping and ignores what the answer carries,
  and a host refuses a hello it does not recognise. `clients/browser` says
  the same as the .NET library, and speaks exchanges the same way:
  `outbound-exchange.js` and `incoming-exchange.js` mirror `ExchangeSender`,
  `ExchangeAttempt`, `OutboundExchange`, `IncomingExchange` and
  `ExchangeRegistry`. The one difference is how a page is handed content — whole,
  once it has all arrived, rather than as a stream — which changes nothing on
  the wire.
- **Bytes moving are a heartbeat.** On a link saturated by a large exchange a
  ping's answer queues behind the very bytes that prove the peer is there, and
  a session condemned for that ended the upload keeping it busy — at 0%, over
  and over. `MovingStream` records when any bytes last moved; a ping or an
  exchange that falls silent while others move does not end the session. A
  ping goes on an uncounted stream so it can never excuse itself.
- **A channel is not a transfer and not a message.** `OpenChannelAsync` is
  ordered within the channel and *not durable*: it ends with the session and
  is never resumed, which is the point rather than a gap. `docs/channels.md`
  is the specification, and `clients/browser` speaks it: `link.onChannel` and
  `link.openChannel` are `link-channel.js`, the shape of `LinkChannel.cs`. A
  name nothing is listening for is refused rather than swallowed.
- **A stream is a channel's framing both ways, plus what the transport does.**
  `OpenStreamAsync` / `OnStream` (frame 8) give an ordinary `Stream` with a
  half-close; `docs/streams.md` is the specification, `PairedLinkStream.cs`
  and `link-stream.js` the two halves. A read of 0 means the other end ended
  its writes and nothing else does. The endings stay true only because of two
  rules about the transport stream underneath: after the end marker an end
  keeps it open while it still reads, and after the abort marker (`0xFFFFFFFF`)
  it keeps it open until the other end has read the marker and let go. Closing
  at once raced the marker, and on QUIC the far writer heard `StreamAborted`
  first and reported `PeerClosed` for an abort. Each end reads ahead one piece
  on its own task, which is the only way a writer learns the far end let go —
  and a write that hears that never decides the ending from the transport,
  which says the same for both: it lets the read-ahead past the pacing, where
  the marker already is, and takes the ending it finds. Past two unread pieces
  the read-ahead is waiting, not reading, so a tunnel was told a cut connection
  had finished.
- **A host may hold several peers.** `HostManyAsync` is the real thing;
  `HostAsync` is it with `MaxPeers = 1` behind `ILink`, and refuses options
  asking for more rather than narrowing them, because narrowing unpairs stored
  peers. Never give the facade pairing rules of its own — the two would drift, and the drift would be in
  who is let in. `MaxPeers` is a *security* bound: every admitted peer reaches
  the application's handler, and lowering it unpairs the peers already stored —
  `PairingRecord.EnforcePeerLimitAsync`, run before a host starts, drops the
  ones seen longest ago. `ILinkPeer.Name` comes from the other machine and
  is authenticated by nothing.
- **The stored file is versioned.** Version 1 held one peer and one offer;
  version 2 holds a list of each and is what is written now. A version 1 file
  is folded into the new shape on read, and an older build refuses a version 2
  file rather than losing every peer but the first. `LinkHello` does the same
  job on the wire: a bare pairing token is read as the older shape, so the
  browser client still pairs.
- **Writing into a dead session succeeds.** The bytes go to a relay with
  nobody to hand them to, so a broken link is silent rather than faulty.
  Anything that must notice needs a heartbeat and a per-request timeout.
- **A backoff belongs to the end that dials.** The two ends of a link share
  one supervision loop, and the pause it keeps between attempts paces
  something only on the end that makes them. On a host the session is handed
  in by the accept loop, already handshaken, and nobody serves it until the
  loop takes it — so the pause is dead time in which the machine at the other
  end is connected, asking, and hearing nothing. It doubles towards
  `MaxReconnectDelay`, and once it exceeds the far end's `HeartbeatInterval`
  plus `RequestTimeout`, that end gives up and re-dials inside every pause;
  each re-dial replaces the session whose connection is still waiting, so the
  loop finally picks up one the node has already closed. Two machines flapped
  like that for as long as both were switched on. `ISessionSource.PauseAsync`
  is where the difference lives.
- **A session the node takes away is not a misused object.** `ObjectDisposedException`
  is the truth only when the caller disposed its own connection.
  `Relay1Connection.CloseAsync` and `TailcatConnection.CloseAsync` carry the
  reason the node had — the peer re-dialled, a record was lost, the node was
  shut down — on both transports, because otherwise
  every one of those reaches an operator's log as "Cannot access a disposed
  object", which names the type that noticed and nothing that happened.
- **A hello is answered once per session, whatever arrives.** A dialler resends
  its hello every half second, so over a slow relay copies overlap. They used to
  be answered on tasks of their own: two copies each built a session under a
  different relay1 key, and a repeat was answered with no key at all. Either
  way the dialler got a session nothing it sent could open, or gave up with
  "agreed to relay1 without sending an ephemeral key". `TailcatNode` now takes
  a striped per-peer lock around the answer and re-sends the session's own key.
- **The relay says more than packets.** `PeerGone`, `Health` and `Restarting`
  were read and dropped; they surface as `DerpNotice` from `DerpClient`,
  `DerpConnection` and `DerpRegionPool`, and as `ITailcatObserver.RelayPeerGone`,
  `RelayHealth` and `RelayRestarting`. A link that comes up and falls silent
  every few seconds, with `RelayPeerGone` beside it, is the other machine losing
  its relay connection (often two processes logged in under one key), not this end.
- **A relay connection can die without ending.** A stateful firewall that loses
  track of the TCP flow (a receive window that closed and reopened was enough in
  the field) drops everything on it both ways while both ends hold it open, and
  Windows gives up only after 20+ s of retransmissions. `DerpConnection` pings
  the relay 1 s after a send that got nothing back (15 s when idle) and abandons
  the connection if no frame at all arrives within 2 s; an abandoned connection
  counts as having held, so the reconnect does not back off. Tight on purpose:
  QUIC gives up on a peer after ~16 s without an acknowledgement, and slow
  verdicts on two cuts in a row reached it. The timings are internal constants
  (`DerpLiveness`), not settings.
  `clients/browser/src/derp.js` does the same check on the same timings
  (`DERP_LIVENESS`), timing a ping from when it leaves the WebSocket's buffer,
  and closes the socket; the link dials again. It does *not* resend: there a
  relay1 session ends with its WebSocket, and the link resumes exchanges on the
  next one.
- **What a dead relay connection swallowed is sent again.** `RecentlySent` keeps
  what went out lately; on reconnecting, everything sent from 1 s before the
  dead connection's last frame goes out first, in order, and only then does the
  replacement take new sends (`LostPacketResender`). QUIC ignores the copies by
  packet number and relay1 by record counter (a counter already seen is skipped,
  in .NET and in `relay1.js`). This is what keeps a QUIC session and its
  channels alive through cuts every few seconds — `RelayChaosTests` does exactly
  that with defaults only, and failed without it. Three things follow from how
  it is built:
  - While no replacement is in place, a send is *not* written into the dead
    connection: it is recorded and goes out with the resend. Sends wait for the
    first attempt at a replacement for at most 2 s, and not at all after that,
    so a relay that stays down costs a sender nothing but the packet's delay.
    Once a replacement is up and resending, a send waits at most 500 ms and
    then goes behind the backlog: `PeerLink` awaits its relay probe before its
    direct keepalives, and an unbounded wait let a working direct path time out.
  - The backlog is bounded by memory (16 MiB), not by age: an outage keeps
    everything sent during it, and the replacement sends all of it first. Past
    the bound the oldest go, which a relay1 session sees as a gap and ends on;
    the exchanges above resume from their offsets on the next session.
  - Each resent packet has `DerpLiveness.Timeout` to go out; missing it fails
    the attempt like a dropped connection, so a replacement cut straight after
    its handshake cannot hold the connection lock for good.

  A cut on the *receiving* side is still repaired only by QUIC's own timers.
- **The relay is for finding each other.** A direct path that stops answering is
  punched for again at once, then after 5, 10, 20… up to 60 s while it keeps
  failing (it used to be a flat 30 s). Chaos tests switch direct paths off with
  `FakeRelayGatewayFactory.DirectPaths = false`, because loopback always punches.
- **A single-file publish loses msquic.dll.** QUIC then reports itself missing
  and every session goes through the relay, silently. The bundled msquic (below)
  is copied beside the executable with `ExcludeFromSingleFile`, and with it
  turned off `Tailcat.Link.targets` still copies the runtime's there; `LinkHost`
  warns when a Windows reports no QUIC; the CI job `single-file-quic` publishes
  a consumer that way and fails without QUIC.
- **relay1 remembers which peer streams were opened, not which were closed.**
  A frame for a stream this end closed must not reopen it, and ids can arrive
  out of turn, so something per id is kept. Counting closures kept every id
  closed after one the peer still held open — a game's channel under a stream
  of requests — one per request for the life of the session, in both
  `Relay1Connection.cs` and `relay1.js`. Counting openings keeps only the
  out-of-turn window. A receiver also holds the peer to the credit it granted
  and ends a session that sends past it: both writers wait for credit, and
  what a peer ignoring it sent was buffered without a bound before pairing.
- **MsQuic drops the first datagram from an address it has not heard from**
  (Windows; Schannel and OpenSSL builds alike; plain sockets do not). Every
  handshake lost the client's first Initial at the listener and the server's
  first answer at the client, and waited out a 1 s probe timeout for each:
  1.5–3 s over the relay, ~1 s even on loopback with no tailcat code at all.
  `UdpBridge` sends one byte to its local QUIC endpoint before the first real
  datagram (`FlowOpener`); a session over the relay is up in 0.2–0.45 s.
  Anything else that hands datagrams to msquic from a new socket owes the same.
- **On QUIC, a request waited for things that were not its answer.** Two, and
  each cost a whole round trip on a direct path (85 ms where the path took 41,
  found by `tools/field-test`): closing a `QuicStream` waits for the other end
  to close its half, and the answer's release awaited the whole attempt,
  closing included — so a request whose answer had arrived is now handed back
  at once and the rest finishes behind it (`ExchangeSender`); and a small
  exchange written as several flushed writes went out as several packets that
  QUIC paced apart, so an answer's body landed a round trip after its header
  every few requests — small frames now go as one write (`CoalescingStream`).
  Neither shows on loopback or over the relay; measure on a real path.
- **Half a DERP frame poisons the connection.** A send cancelled after the
  header reached the wire left five bytes the relay took for the next frame's
  header, and every packet after it was misrouted until the process ended —
  which looked exactly like a peer that never answered. `DerpFrameStream`
  writes header and payload as one write and closes the stream when a write
  fails anyway, so the connection is reconnected rather than silently out of
  step. Anything else framing bytes over a stream owes the same. Closing it
  also fails the writers queued behind a stuck write: its write lock is never
  disposed, because a disposed `SemaphoreSlim` wakes nobody and they waited
  for good. The liveness ping's write has a deadline of its own for the same
  reason — unbounded, the check stopped at the very connection it was for.

## Conventions

- **Comments explain *why*, never *what*.** The bar: would a competent reader
  wonder why this is here? Most of the comments in this repo record a
  constraint, a failure mode, or a decision — that is what they are for.
- **Tests are xUnit v3 + `TestContext.Current.CancellationToken`.** Name them
  after the behaviour, not the method. Tests ported from Go keep the Go test's
  intent and say so in the summary.
- **Live tests are opt-in** behind `TAILCAT_LIVE_TESTS=1`: they use
  Tailscale's public, rate-limited relays, so CI must not depend on them.
  Give them generous timeouts — a shared relay under load varies a lot.
  Because CI never runs them, a live test is *extra* coverage, never the only
  coverage: `tests/Tailcat.TestSupport` holds an in-memory DERP relay, the
  gateway factory that builds real nodes against it, and a manually advanced
  clock; `TailcatNodeOptions.ConnectRelay` is the seam that stands a whole
  node up against them offline. That project ships as a package, so its public
  surface is documented and is somebody else's API — change it accordingly.
- **Every `IAsyncDisposable` here is idempotent** (`_disposed` guard) and has
  a `DisposingTwiceIsHarmless` test. Keep that true for new ones.
- **Anything measuring time takes a `TimeProvider`**, so tests never sleep.

## What is deliberately not here

Interop with the Go implementation (this uses QUIC, not WireGuard), the SSH
server, Go's js/wasm build (a browser gets `clients/browser` instead), and a
userspace TCP/IP stack. "What was not ported, and why" in
`docs/internals.md` is the authority; keep it honest when scope changes.

**Hole punching between two different NATs is verified** — a home connection
to an LTE carrier NAT, 69 ms relayed down to 30 ms direct, using
`tailcat-demo`. Four defects had made it impossible rather than unlikely, all
of them silent because a relayed session still works: the DERP map's relays
answer no STUN so no node learned its public address; region ranking
therefore measured nothing and every node chose New York; punching ran for
five seconds once and was never retried; and on Windows `SIO_UDP_CONNRESET`
let one bounced probe abort the receive a peer's answer was arriving on. The
`docs/internals.md` tells the whole story. `ITailcatObserver.DirectProbeSent` and
`DatagramArrived` are what made it diagnosable — reach for them first when a
path will not form, because a failed punch looks exactly like a peer that is
switched off.

**Tailcat.Link carries its own msquic.dll, on every Windows.** Every msquic
released so far leaks on Windows when a connection attempt times out
(microsoft/msquic#6333, merged, in no release) — .NET's 2.5.12, Windows 11's,
Microsoft's OpenSSL package 2.6.4 — and a link makes such attempts as a matter
of course. `src/Tailcat.Link/native/msquic/` holds 2.6.4 with the fix for x64,
x86 and arm64, built by `build.ps1` there; its README says from what, and when
it can go. Built against OpenSSL, because Windows 10's Schannel has no TLS 1.3
and `System.Net.Quic` refuses a Schannel msquic there: one DLL is QUIC on
Windows 10 and 11 alike. `Tailcat.Link.targets` copies it beside the
application, drops the runtime's copy from a self-contained one, and for an
application built for a `win-*` runtime sets `System.Net.Quic.AppLocalMsQuic`
in runtimeconfig; for one built for no runtime `BundledMsQuic` — a module
initializer in `Tailcat.Net`, because the runtime reads the switch once — sets
it on Windows only, since on Linux the switch would hide `libmsquic`.
`TailcatLinkBundledMsQuic=false` is the way out. The repository's demo and QUIC
test projects import the targets, so they run on it too. The cost: an msquic
security fix reaches applications only through a rebuilt DLL and a new
`Tailcat.Link`. `BundledMsQuicTests` checks each DLL is built for its
architecture and carries the `-tailcat` version suffix.

**QUIC is narrower than "Windows, Linux, macOS"**: Windows 10 has none of its
own and Linux needs `libmsquic` from the distro. That is no longer fatal — such a
node offers only `relay1` and works, relayed. A pair that can do QUIC still
does, because the transport list is in preference order.
