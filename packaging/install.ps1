[CmdletBinding()]
param(
    [string]$Source = "",
    [switch]$NoStartMenu,
    [switch]$Autostart,
    [switch]$Uninstall,
    [switch]$PurgeConfig
)

$ErrorActionPreference = "Stop"

$AppName = "ThumbGlide"
$ExeName = "ThumbGlide.exe"
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$InstallExe = Join-Path $InstallDir $ExeName
$StartMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$Shortcut = Join-Path $StartMenuDir "$AppName.lnk"
$RunKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"

function Stop-Running {
    if (-not (Get-Process -Name $AppName -ErrorAction SilentlyContinue)) {
        return
    }

    foreach ($candidate in @($InstallExe, $Source)) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            & $candidate --quit | Out-Null
            break
        }
    }

    Start-Sleep -Milliseconds 800
    Get-Process -Name $AppName -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue
}

if ($Uninstall) {
    Stop-Running
    Remove-Item -LiteralPath $Shortcut -Force -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $RunKey -Name $AppName -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $InstallDir -Recurse -Force -ErrorAction SilentlyContinue

    if ($PurgeConfig) {
        Remove-Item -LiteralPath (Join-Path $env:APPDATA $AppName) -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $env:LOCALAPPDATA $AppName) -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "$AppName uninstalled."
    return
}

if (-not $Source) {
    $Source = Join-Path $PSScriptRoot "..\artifacts\win-x64\$ExeName"
}

if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
    throw "Executable not found: $Source. Run .\build.ps1 -Publish first, or pass -Source."
}

$Source = (Resolve-Path -LiteralPath $Source).Path

Stop-Running
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

if (-not [string]::Equals($Source, $InstallExe, [StringComparison]::OrdinalIgnoreCase)) {
    Copy-Item -LiteralPath $Source -Destination $InstallExe -Force
}

if (-not $NoStartMenu) {
    New-Item -ItemType Directory -Force -Path $StartMenuDir | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($Shortcut)
    $link.TargetPath = $InstallExe
    $link.Arguments = "--tray"
    $link.WorkingDirectory = $InstallDir
    $link.Description = $AppName
    $link.IconLocation = "$InstallExe,0"
    $link.Save()
}

if ($Autostart) {
    New-Item -Path $RunKey -Force | Out-Null
    Set-ItemProperty -Path $RunKey -Name $AppName -Value "`"$InstallExe`" --tray"
    Write-Host "Autostart enabled."
}

Write-Host "Installed $AppName to $InstallDir"
if (-not $NoStartMenu) {
    Write-Host "Start menu shortcut: $Shortcut"
}
Write-Host "Run: `"$InstallExe`" --tray"
