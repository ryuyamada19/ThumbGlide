[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Publish,
    [switch]$Clean,
    [switch]$SkipWindowsTests,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

function Find-DotNet {
    $candidates = @(
        "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe",
        "$env:ProgramFiles\dotnet\dotnet.exe",
        "${env:ProgramFiles(x86)}\dotnet\dotnet.exe"
    )

    foreach ($candidate in $candidates) {
        if (-not (Test-Path $candidate)) { continue }
        $sdks = & $candidate --list-sdks 2>$null
        if ($sdks -match '^8\.') { return $candidate }
    }

    throw "No .NET 8 SDK found. Install it with: winget install Microsoft.DotNet.SDK.8"
}

function Test-FileLocked {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    try {
        $stream = [System.IO.File]::Open($Path, 'Open', 'ReadWrite', 'None')
        $stream.Dispose()
        return $false
    } catch {
        return $true
    }
}

$dotnet = Find-DotNet

# A wedged ThumbGlide process (or a stuck test host) keeps its own binaries
# locked. That is a leftover-process problem, not a source problem, so fall back
# to a scratch output tree instead of failing the build.
$baseOutputPath = $null

function Get-DotNetArgs {
    param([string[]]$Arguments)

    $list = [System.Collections.Generic.List[string]]::new()
    $list.AddRange($Arguments)
    if ($baseOutputPath) { $list.Add("-p:BaseOutputPath=$baseOutputPath") }
    return $list.ToArray()
}

# Out-Host keeps the tool output on the console instead of letting it leak into
# a return value (which would silently swallow a whole build log).
function Invoke-DotNet {
    param([string[]]$Arguments)

    & $dotnet (Get-DotNetArgs $Arguments) | Out-Host
    $script:lastDotNetExitCode = $LASTEXITCODE
}

# `dotnet run --no-build` ignores -p:BaseOutputPath and happily executes a stale
# copy from the project's normal bin folder. When the build went to a scratch
# tree, run the freshly built assembly directly instead.
function Invoke-TestProject {
    param(
        [string]$Project,
        [string]$TargetFramework,
        [string]$AssemblyName
    )

    if ($baseOutputPath) {
        $assembly = Join-Path $baseOutputPath "$Configuration\$TargetFramework\$AssemblyName.dll"
        if (-not (Test-Path -LiteralPath $assembly)) {
            throw "Test assembly not found: $assembly"
        }

        & $dotnet exec $assembly | Out-Host
    }
    else {
        & $dotnet run --project $Project -c $Configuration --no-build | Out-Host
    }

    $script:lastDotNetExitCode = $LASTEXITCODE
}

if ($Clean) {
    Invoke-DotNet @("clean", ".\ThumbGlide.sln", "-c", $Configuration)
}

Invoke-DotNet @("build", ".\ThumbGlide.sln", "-c", $Configuration)
$buildExitCode = $script:lastDotNetExitCode
if ($buildExitCode -ne 0) {
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $baseOutputPath = Join-Path $env:TEMP "thumbglide-build\bin-$stamp\"
    New-Item -ItemType Directory -Force -Path $baseOutputPath | Out-Null

    Write-Host ""
    Write-Host "Build failed. If a leftover ThumbGlide.exe or test host is still running, it is holding bin\ files open." -ForegroundColor Yellow
    Write-Host "Retrying with a scratch output tree: $baseOutputPath" -ForegroundColor Yellow
    Invoke-DotNet @("build", ".\ThumbGlide.sln", "-c", $Configuration)
    $buildExitCode = $script:lastDotNetExitCode
}
if ($buildExitCode -ne 0) { exit $buildExitCode }

if ($Test) {
    Invoke-TestProject -Project ".\tests\ThumbGlide.Tests" -TargetFramework "net8.0" -AssemblyName "ThumbGlide.Tests"
    if ($script:lastDotNetExitCode -ne 0) { exit $script:lastDotNetExitCode }

    # The smoke test installs a real mouse hook and injects a wheel packet, so it
    # needs an interactive desktop and a clean input stack (not a locked screen
    # or a remote session with a stalled hook).
    if (-not $SkipWindowsTests) {
        Invoke-TestProject -Project ".\tests\ThumbGlide.Windows.Tests" -TargetFramework "net8.0-windows" -AssemblyName "ThumbGlide.Windows.Tests"
        if ($script:lastDotNetExitCode -ne 0) { exit $script:lastDotNetExitCode }
    }
}

if ($Publish) {
    $out = Join-Path $root "artifacts\win-x64"

    # Do not publish into a directory whose executable is still locked; the copy
    # would fail halfway and leave a mixed 0.1.x image behind.
    if (Test-FileLocked (Join-Path $out "ThumbGlide.exe")) {
        $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
        $out = Join-Path $root "artifacts\win-x64-$stamp"
        Write-Host ""
        Write-Host "artifacts\win-x64\ThumbGlide.exe is locked by a running process." -ForegroundColor Yellow
        Write-Host "Publishing a fresh copy to $out instead. Restart Windows to clear the lock." -ForegroundColor Yellow
    }

    & $dotnet publish .\src\ThumbGlide.App\ThumbGlide.App.csproj `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $out
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "Published to $out"
    Write-Host "Run $(Join-Path $out 'ThumbGlide.exe') to start the tray application."
}
