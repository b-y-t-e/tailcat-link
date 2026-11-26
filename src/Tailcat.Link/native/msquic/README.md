# The msquic.dll Tailcat.Link carries

`x64/`, `x86/` and `arm64/` hold msquic built for Windows. `Tailcat.Link.targets`
puts the one for the application's architecture beside it, and the runtime
loads it instead of its own copy, on every Windows.

## Why it is here

Every msquic released so far leaks on Windows when a connection attempt times
out: the receive buffer of the socket being torn down is never freed
([microsoft/msquic#6333](https://github.com/microsoft/msquic/pull/6333), found
through [dotnet/runtime#134161](https://github.com/dotnet/runtime/issues/134161)).
A link makes attempts that never form as a matter of course — a punch that
fails, a peer that is switched off, a session replaced mid-handshake — so a
long-running process grew without bound. The fix is merged into msquic's
`main` (cf4f25348, 2026-09-26) and is in no release: not 2.6.4, not 2.5.13,
not on any `release/*` branch. .NET 10.0.15 ships msquic 2.5.12, Windows 11
loads that, and Microsoft's OpenSSL package is 2.6.4 — all three leak.

It is built against OpenSSL, not Schannel, because Windows 10's Schannel has no
TLS 1.3 and `System.Net.Quic` refuses a Schannel msquic there. The OpenSSL
build runs on Windows 10 and 11 alike, so one DLL serves every Windows.

## What it is

- msquic **v2.6.4** (4504c5356), the release Microsoft's
  `Microsoft.Native.Quic.MsQuic.OpenSSL` 2.6.4 is built from;
- plus **#6333** cherry-picked (`datapath_winuser.c`, two lines: free the
  receive block when the socket is already running down);
- plus build flags only: no `/analyze` (a false C28020 in `crypto_tls.c` with
  newer MSVC, under `/WX`) and no PGO profile (fits only Microsoft's linker).
- TLS: OpenSSL 3.5 (msquic's `submodules/openssl` at that tag), linked
  statically; the CRT linked statically too, as Microsoft builds it.
- Version suffix `-tailcat` in the file's version resource, which is how a
  crash dump or `BundledMsQuicTests` tells it from Microsoft's.

`build.ps1` is the whole build; its header lists what it needs.

## When it can go

When a .NET 10 servicing release ships an msquic that contains #6333 (check the
`msquic.dll` version in `dotnet\shared\Microsoft.NETCore.App\10.0.*`), Windows
11 no longer needs this. Windows 10 still needs an OpenSSL msquic: once
`Microsoft.Native.Quic.MsQuic.OpenSSL` is released with the fix, go back to
depending on it — the git history before this folder existed has exactly that
— or keep this one and rebuild it from that release.

Until then a security fix in msquic reaches applications only through a new
`Tailcat.Link` built from it. Watch msquic's releases.

## Licences

msquic is MIT (`LICENSE.msquic`); OpenSSL 3 is Apache 2.0 (`LICENSE.openssl`).
Both travel in the package beside the DLLs.
