// Copyright (c) Andrzej Ból and contributors
// SPDX-License-Identifier: BSD-3-Clause

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Tailcat.Net.Tests;

public sealed class BundledMsQuicTests
{
    [Fact]
    public void AWindowsWithTheDllBesideTheApplicationLoadsThatOne()
    {
        bool set = false;

        bool applied = BundledMsQuic.Apply(windows: true, besideApplication: true, alreadyDecided: false, () => set = true);

        Assert.True(applied);
        Assert.True(set);
    }

    [Theory]
    // Linux and macOS: the switch would look for a libmsquic beside the
    // application and hide the system's.
    [InlineData(false, true, false)]
    // Nothing beside the application to load: switching would find no msquic.dll.
    [InlineData(true, false, false)]
    // The application decided for itself, either way.
    [InlineData(true, true, true)]
    public void EverythingElseIsLeftAsItIs(bool windows, bool besideApplication, bool alreadyDecided)
    {
        bool set = false;

        bool applied = BundledMsQuic.Apply(windows, besideApplication, alreadyDecided, () => set = true);

        Assert.False(applied);
        Assert.False(set);
    }

    [Theory]
    [InlineData("x64", 0x8664)]
    [InlineData("x86", 0x014C)]
    [InlineData("arm64", 0xAA64)]
    public void EachArchitectureCarriesADllBuiltForIt(string arch, int machine)
    {
        // Tailcat.Link.targets picks the folder by the application's
        // architecture and sets the switch that makes it the only msquic the
        // runtime tries. A DLL for another machine in that folder is QUIC gone
        // on every Windows, and nothing but a relayed link would say so.
        string dll = Path.Combine(RepositoryRoot(), "src", "Tailcat.Link", "native", "msquic", arch, "msquic.dll");
        Assert.True(File.Exists(dll), $"{dll} is missing");

        byte[] image = File.ReadAllBytes(dll);
        int pe = BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(0x3C));
        Assert.Equal(machine, BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(pe + 4)));

        // The suffix build.ps1 gives it, which is what tells this build from
        // Microsoft's unpatched one. Only Windows reads version resources.
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains("-tailcat", FileVersionInfo.GetVersionInfo(dll).ProductVersion, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OnWindowsTheRuntimeLoadsTheBundledDll()
    {
        // This project imports Tailcat.Link.targets as an application gets it
        // from the package, so this process is such an application. Every QUIC
        // test here skips itself on a machine without QUIC, which is exactly
        // what a bundled DLL that failed to load would look like.
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("the bundled msquic is for Windows");
        }
        RuntimeHelpers.RunModuleConstructor(typeof(TailcatNode).Module.ModuleHandle);

        Assert.True(System.Net.Quic.QuicListener.IsSupported, "no QUIC from the bundled msquic.dll");
        ProcessModule? msquic = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
            .FirstOrDefault(m => string.Equals(m.ModuleName, "msquic.dll", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(msquic);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "msquic.dll"), msquic.FileName, ignoreCase: true);
        Assert.Contains("-tailcat", msquic.FileVersionInfo.ProductVersion, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? at = new(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            if (File.Exists(Path.Combine(at.FullName, "Directory.Packages.props")))
            {
                return at.FullName;
            }
        }
        throw new InvalidOperationException("not inside the repository");
    }
}
