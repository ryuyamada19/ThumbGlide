# Contributing

Thanks for taking a look. ThumbGlide is a small Windows tray app; the most
useful contributions are bug reports with a `--diagnose` dump, compatibility
notes for specific apps, and focused pull requests.

## Prerequisites

- Windows 10 or 11 (the hook and smoke tests need an interactive desktop).
- .NET 8 SDK. The build script looks for
  `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` first, then the usual install
  locations, and refuses a runtime-only install.

## Build and test

```powershell
.\build.ps1 -Test       # build, run 70 core tests and 15 Windows smoke tests
.\build.ps1 -Publish    # self-contained single-file build in artifacts\win-x64
```

The Windows smoke tests install a real low-level mouse hook and inject a wheel
packet. Run them on an unlocked desktop, not over RDP with a stalled input
stack. If a leftover process holds `bin\` open, the script retries in a scratch
output tree automatically.

## Ground rules

1. **The hook must never block.** Do any parsing, probing or I/O off the hook
   thread; the callback only reads cached state and enqueues work.
2. **Fail open.** If classification, injection or config loading fails, the
   original wheel event must still reach the foreground window.
3. **Preserve the config file.** Tray edits rewrite only the affected key so
   comments and formatting survive. Unknown keys are rejected at parse time.
4. **Keep the core testable.** Model and policy code belongs in
   `src/ThumbGlide.Core` with no Windows dependencies; Win32 and device code
   belongs in `src/ThumbGlide.App`.
5. **Warnings are errors.** The build treats warnings as errors and is
   deterministic; a PR that adds a warning will not compile.

## Adding a test

The test projects are plain console runners, not a framework. Add a case with
`Test.Add("name", () => { ... })` in `tests/ThumbGlide.Tests` or
`tests/ThumbGlide.Windows.Tests` and keep the printed counts honest.

## Pull requests

- Keep the change focused and explain the user-visible behaviour.
- Mention the app, device and Windows build you tested on.
- Update `README.md` and `docs/` when a config key, default or failure mode
  changes.
- Do not rename the `hscroll_*` keys or change profile constants without a
  compatibility note; users have existing config files.

## Licensing

The project is MIT licensed (see `LICENSE`). The velocity model and profile
constants are derived from the upstream ScrollShift project, whose MIT notice is
reproduced in `NOTICE.md`. By contributing you agree that your work is licensed
under the same MIT terms, and you confirm you have the right to submit it.
