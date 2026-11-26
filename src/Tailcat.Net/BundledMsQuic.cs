// Copyright (c) Andrzej Ból and contributors
// SPDX-License-Identifier: BSD-3-Clause

using System.Runtime.CompilerServices;

namespace Tailcat.Net;

/// <summary>
/// Has the runtime load the msquic.dll beside the application — the one
/// <c>Tailcat.Link</c> carries — on every Windows.
/// </summary>
/// <remarks>
/// <para>
/// That build carries a fix for a leak in every msquic released so far: a
/// connection attempt that timed out left its receive buffer behind, and a
/// node makes attempts that never form as a matter of course. It is built on
/// OpenSSL, so it also brings QUIC to a Windows whose Schannel has no TLS 1.3
/// — Windows 10, Server 2019 — which the runtime's own copy refuses there.
/// </para>
/// <para>
/// <c>Tailcat.Link.targets</c> puts it beside the application and, for one
/// built for a Windows runtime, sets the switch itself. One built for no
/// runtime in particular may run on Linux, where the switch would hide
/// libmsquic, so it is set here, on Windows only, and only when there is
/// something beside the application to load.
/// </para>
/// <para>
/// A switch the application set itself is left alone, either way. And it has
/// to be decided before anything asks whether QUIC is supported: the runtime
/// reads the switch once. That is why it runs when this assembly loads — an
/// application that used QUIC before touching this library has decided
/// already, and gets what it decided.
/// </para>
/// </remarks>
internal static class BundledMsQuic
{
    /// <summary>The runtime's switch: load msquic.dll from beside the application.</summary>
    internal const string AppLocalMsQuic = "System.Net.Quic.AppLocalMsQuic";

    /// <summary>What was decided when the library loaded, for the warning that explains it.</summary>
    internal static bool Applied { get; private set; }

#pragma warning disable CA2255 // A library's module initializer, on purpose: it must run before anything in the process reads the runtime's switch, and the first use of this library is the latest that can be.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void ApplyOnLoad()
    {
        try
        {
            Applied = Apply(
                windows: OperatingSystem.IsWindows(),
                besideApplication: File.Exists(Path.Combine(AppContext.BaseDirectory, "msquic.dll")),
                alreadyDecided: AppContext.TryGetSwitch(AppLocalMsQuic, out _),
                set: () => AppContext.SetSwitch(AppLocalMsQuic, true));
        }
#pragma warning disable CA1031 // Nothing here may stop the library loading: at worst the node runs on the runtime's msquic, as it would have anyway.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>The decision itself, apart from the process it is made in.</summary>
    internal static bool Apply(bool windows, bool besideApplication, bool alreadyDecided, Action set)
    {
        if (!windows || !besideApplication || alreadyDecided)
        {
            return false;
        }
        set();
        return true;
    }
}
