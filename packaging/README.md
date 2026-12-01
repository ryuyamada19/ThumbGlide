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
`manifests/r/RyuYamada/ThumbGlide/<version>/` in a fork of
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), run
`winget validate`, then open a pull request. Future versions need a new
`PackageVersion`, a new `InstallerUrl` and the matching `InstallerSha256`.

## Release checklist

The tag-driven `.github/workflows/release.yml` workflow does the mechanical
part: it verifies the tag against `Directory.Build.props`, builds, runs the core
tests, publishes the self-contained executable, writes a SHA-256 file, extracts
the matching `CHANGELOG.md` section and creates or updates the GitHub release.
The Windows smoke tests stay local because hosted runners have no interactive
desktop.

1. Bump `Version` in `Directory.Build.props` and `FileVersion` /
   `InformationalVersion` in `src/ThumbGlide.App/ThumbGlide.App.csproj`.
2. Move the `Unreleased` entries in `CHANGELOG.md` into a dated `## X.Y.Z`
   section. The workflow refuses to release without one.
3. Run `.\build.ps1 -Test` and, optionally, `.\build.ps1 -Publish` for a local
   smoke check.
4. Commit and push `main`, then tag and push the tag:

   ```powershell
   git tag vX.Y.Z
   git push origin vX.Y.Z
   ```

5. Confirm the workflow run and the release. The release notes contain the
   SHA-256 of the uploaded asset.
6. Update `winget/` with the new `PackageVersion`, `InstallerUrl` and the hash
   from that release, then validate:

   ```powershell
   winget validate --manifest .\packaging\winget
   ```

   The hash must come from the released asset, not from a local publish; a
   single-file publish is not guaranteed to be byte-identical across machines.
7. Commit the updated winget manifest and submit it to
   [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) as described
   above.

For a retry, run the **release** workflow manually with the existing tag; it
uploads the assets with `--clobber` and rewrites the notes.
