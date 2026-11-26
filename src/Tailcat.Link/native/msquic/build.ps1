# Builds the msquic.dll that Tailcat.Link carries, for x64, x86 and arm64.
#
# Run from a clone of microsoft/msquic checked out at the commit README.md
# names, with the openssl and clog submodules initialised:
#
#   powershell -File src\Tailcat.Link\native\msquic\build.ps1 -MsQuic D:\work\sources\msquic
#
# Needs Visual Studio 2022 (or its Build Tools) with the x64, x86 and ARM64 C++
# tools, CMake, NASM and Strawberry Perl. OpenSSL's Configure does not run
# under Git's perl, and without NASM OpenSSL builds without its assembly,
# which is several times slower at the AES and ChaCha that carry every packet.

param(
    [Parameter(Mandatory = $true)] [string] $MsQuic,
    [string[]] $Arch = @("x64", "x86", "arm64")
)

$ErrorActionPreference = "Stop"
# powershell -File hands "-Arch x86,arm64" over as one string.
$Arch = $Arch | ForEach-Object { $_ -split "," } | Where-Object { $_ }
$out = $PSScriptRoot

# Strawberry ahead of anything else called perl.exe, Git's especially.
$env:PATH = "C:\Strawberry\perl\bin;C:\Strawberry\c\bin;C:\Program Files\NASM;$env:PATH"

$platforms = @{ x64 = "x64"; x86 = "Win32"; arm64 = "ARM64" }

foreach ($a in $Arch) {
    $build = Join-Path $MsQuic "build\tailcat-win-$a"
    # Each setting is the one Microsoft's own OpenSSL package is built with,
    # but for the version suffix, which is how a dump or a log tells this
    # build from theirs.
    & cmake -S $MsQuic -B $build -G "Visual Studio 17 2022" -A $platforms[$a] `
        -DQUIC_TLS_LIB=openssl `
        -DQUIC_BUILD_SHARED=ON `
        -DQUIC_BUILD_TEST=OFF -DQUIC_BUILD_TOOLS=OFF -DQUIC_BUILD_PERF=OFF `
        -DQUIC_ENABLE_LOGGING=OFF `
        -DQUIC_STATIC_LINK_CRT=ON -DQUIC_STATIC_LINK_PARTIAL_CRT=ON `
        -DQUIC_VER_SUFFIX=-tailcat
    if ($LASTEXITCODE -ne 0) { throw "configuring $a failed" }

    # No node reuse: MSBuild nodes left running hold Visual Studio's
    # installer off (exit 8006), which is how the ARM64 tools get added.
    & cmake --build $build --config Release --target msquic --parallel -- /nodeReuse:false
    if ($LASTEXITCODE -ne 0) { throw "building $a failed" }

    $target = Join-Path $out $a
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item (Join-Path $build "bin\Release\msquic.dll") $target -Force
    Write-Host "msquic.dll for $a -> $target"
}
