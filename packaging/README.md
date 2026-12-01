# Packaging

Two paths are provided: a per-user installer that works today, and a winget
manifest for the portable executable.

## Per-user installer

`install.ps1` copies the published executable to
`%LOCALAPPDATA%\Programs\ThumbGlide`, adds a Start-menu shortcut, and can opt
into autostart. No administrator rights are needed.

```powershell
# Build first, then install from the default artifacts path.
.\build.ps1 -Publish
.\packaging\install.ps1

# Optional: also start with Windows, or skip the shortcut.
.\packaging\install.ps1 -Autostart
.\packaging\install.ps1 -NoStartMenu

# Install a specific build.
.\packaging\install.ps1 -Source .\artifacts\win-x64\ThumbGlide.exe

# Remove the program (configuration stays).
.\packaging\install.ps1 -Uninstall

# Remove the program and both AppData folders.
.\packaging\install.ps1 -Uninstall -PurgeConfig
```

The app is also usable without installing: run `ThumbGlide.exe` directly from
the release download.

## winget

The manifest in `winget/` describes the portable x64 release.

Validate locally:

```powershell
winget validate --manifest .\packaging\winget
```

Install from the local manifest:

```powershell
winget install --manifest .\packaging\winget
```

To submit to the community repository, copy the three YAML files to
`manifests/r/RyuYamada/ThumbGlide/0.6.0/` in a fork of
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), run
`winget validate`, then open a pull request. Future versions need a new
`PackageVersion`, a new `InstallerUrl` and the matching `InstallerSha256`.

## Release checklist

1. Bump the version in `Directory.Build.props` and
   `src/ThumbGlide.App/ThumbGlide.App.csproj`.
2. Run `.\build.ps1 -Test` and `.\build.ps1 -Publish`.
3. Compute `(Get-FileHash artifacts\win-x64\ThumbGlide.exe -Algorithm SHA256).Hash`.
4. Create a GitHub release tagged `vX.Y.Z` with the executable attached.
5. Update `winget/` with the new version, URL and hash, then validate.
