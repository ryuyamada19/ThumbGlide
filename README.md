# ThumbGlide for Windows

<img src="docs/assets/banner.svg" alt="ThumbGlide — intent-aware mouse-wheel acceleration for Windows" width="100%">

[![build](https://github.com/ryuyamada19/ThumbGlide/actions/workflows/build.yml/badge.svg)](https://github.com/ryuyamada19/ThumbGlide/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/ryuyamada19/ThumbGlide?color=7b61ff)](https://github.com/ryuyamada19/ThumbGlide/releases/latest)
[![license](https://img.shields.io/badge/license-MIT-4cc9f0.svg)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-1b2a44.svg)](https://github.com/ryuyamada19/ThumbGlide/releases/latest)

Intent-aware mouse-wheel acceleration for Windows, modeled on
[ScrollShift](https://github.com/scrollshift-dev/ScrollShift) for Linux.

Slow, deliberate wheel input stays slow and precise. Rapid spins in one
direction become dramatically faster. Everything that is not a wheel packet —
movement, buttons, keyboard input — is untouched, because the app never captures
the pointer device.

```
physical wheel
    ↓
WH_MOUSE_LL low-level hook
    ↓
cadence estimator → bounded acceleration multiplier
    ↓
whole-detent / fine-delta planner
    ↓
SendInput wheel packets (tagged, loop-proof)
    ↓
foreground application
```

Status: **v0.6.1.** The wheel model has 70 unit tests and 19 Windows smoke
tests covering hook installation, event delivery, `SendInput` injection,
synthetic-input suppression, the scrollability probe, the hook watchdog and the
tray menu's accessibility metadata. See
[docs/COMPATIBILITY.md](docs/COMPATIBILITY.md) for the application test matrix.

## At a glance

- **Intent-aware acceleration** — slow input stays precise; fast spins
  accelerate, bounded by the selected profile.
- **Adaptive horizontal thumb wheel** — kept horizontal where the page scrolls
  sideways and folded to vertical where it does not, with per-app
  (`hscroll_apps`, `hscroll_fold_apps`) and per-tab (`hscroll_keep_titles`)
  overrides.
- **Temporary pause** — **Pause > For 30 seconds / 5 minutes / 1 hour** in the
  tray, or `ThumbGlide.exe --pause [seconds]` from a terminal. The saved
  `enabled` setting is unchanged.
- **Self-healing hook** — a watchdog reinstalls the mouse hook if Windows
  silently removed it, without flipping axes or requiring a restart.
- **Config auto-reload** — saving `config.conf` applies within about half a
  second; invalid edits keep the previous settings running.
- **Accessible tray menu** — unique access keys, accessible names and
  descriptions, and a disabled icon that is slashed rather than only recolored.

> **Upgrading from 0.1.0:** 0.1.0 could deadlock inside the input system when a
> wheel packet was injected while the hook thread was busy. A process wedged that
> way cannot be ended from Task Manager and keeps the single-instance lock, so
> the app refused to start again until a restart. 0.1.1 injects from a dedicated
> worker thread and detects instances by talking to them instead of by mutex
> ownership. If you still have a stuck `ThumbGlide.exe` from 0.1.0, restart
> Windows; `ThumbGlide.exe --diagnose` will report it.

## Quick start

Build and test (requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)):

```powershell
.\build.ps1 -Test
```

The Windows smoke suite installs a real low-level hook and injects a wheel
packet, so it needs an unlocked, interactive desktop. On a headless machine use
`.\build.ps1 -Test -SkipWindowsTests`.

If a leftover process locks the normal `bin\` folders, the script rebuilds into a
scratch tree and executes *that* build, so the test results still reflect your
current source.

Run:

```powershell
.\src\ThumbGlide.App\bin\Release\net8.0-windows\ThumbGlide.exe
```

The app starts in the notification area. Double-click the icon to pause or
resume; right-click for profiles, **Thumb wheel priority**, config, log and
autostart. Starting a second copy brings the running one forward instead of
launching a duplicate.

Build a single self-contained executable (no .NET runtime required on the target
machine):

```powershell
.\build.ps1 -Publish
# artifacts\win-x64\ThumbGlide.exe
```

If a running copy still holds that path open, the script publishes to
`artifacts\win-x64-<timestamp>` instead and says so.

## Profiles

The constants are ported unchanged from upstream ScrollShift.

| Profile | Slow → fast | Feel |
| --- | --- | --- |
| `precision` | 0.70x → 2x | careful reading, gentle acceleration |
| `balanced` | 1x → 4x | default; transparent at rest, clear flicks |
| `fast` | 0.45x → 12x | strong traversal for long documents |
| `aggressive` | 0.40x → 16x | very wide range, for large canvases |

Select from the tray menu or edit the config. Tray changes persist.

## Configuration

`%APPDATA%\ThumbGlide\config.conf` is created on first run:

```ini
profile = balanced
hscroll_profile = same
enabled = true
fine_output = true
ctrl_wheel = passthrough
hscroll_fallback = off
hscroll_probe = uia
hscroll_apps =
hscroll_fold_apps =
hscroll_keep_titles =
thumbwheel = auto
```

- `profile` — `precision`, `balanced`, `fast` or `aggressive`.
- `hscroll_profile` — profile for the horizontal thumb wheel; `same` follows
  `profile`. Free-spinning thumb wheels emit a stream of whole detents instead
  of distinct clicks, so `precision` (0.7x–2x) usually feels much smoother than
  the main wheel's profile (balanced reaches 4x).
- `enabled` — pause acceleration without stopping the app.
- `fine_output` — allow sub-detent deltas at the slow end of a profile. Set
  `false` for legacy applications that only understand whole 120-unit notches.
- `ctrl_wheel` — `passthrough` leaves Ctrl+wheel (zoom) untouched;
  `accelerate` applies the normal model.
- `hscroll_fallback` — map a horizontal thumb wheel to vertical scrolling
  (`right` = down): `off`, `auto` or `always`. `auto` folds only when the
  focused window **positively** cannot scroll sideways: classic controls
  through their Win32 scroll ranges, Chromium/Electron pages through UI
  Automation. A wide page therefore keeps horizontal scrolling, while a narrow
  page folds. Windows that expose no signal (Firefox, most custom-drawn apps)
  stay horizontal, because hijacking a working wheel is worse than leaving a
  dead one alone. Chromium reuses one window for every tab, so a title change
  triggers a fresh probe within about a second; switching between a wide and a
  narrow tab does not keep the old axis. `always` folds everywhere except
  `hscroll_apps`; `hscroll_fold_apps` folds the named processes under `auto` as
  well.
- `hscroll_probe` — how `auto` inspects Chromium/Electron windows: `uia`
  (default) asks UI Automation; `basic` never does, so those pages count as
  unknown and stay horizontal. UI Automation turns on the browser's
  accessibility mode while ThumbGlide is running, which costs a little memory
  in that app.
- `hscroll_apps` — comma- or space-separated process names that always keep
  horizontal scrolling, whatever `auto` or `always` decides. Case-insensitive;
  paths and trailing `.exe` are accepted. Useful when a Chromium app is
  classified wrongly.
- `hscroll_fold_apps` — comma- or space-separated process names that are always
  folded into vertical scrolling while folding is enabled. This is the way to
  get folding in an app that exposes no scroll signal: Firefox is the main
  example, so `hscroll_fold_apps = firefox` makes its normal pages scroll
  vertically. Wide pages in that app fold too, because Windows cannot tell them
  apart. `hscroll_apps` wins if a process is in both lists.
- `hscroll_keep_titles` — comma- or semicolon-separated window-title
  substrings that always keep horizontal scrolling, even when their process is
  in `hscroll_fold_apps`. This is the per-tab exception inside an app Windows
  cannot classify: with `hscroll_fold_apps = firefox`, adding
  `hscroll_keep_titles = - Google Sheets` keeps spreadsheet tabs sideways while
  the rest of Firefox still folds. The leading `- ` avoids matching the Sheets
  home page and articles about Sheets. Matching is case-insensitive and wins
  over the fold list.
- `thumbwheel` — how Logitech HID++ thumb wheels (MX Master and similar) are
  handled: `auto`, `native` or `keep`. Logi Options+ normally **diverts** the
  wheel into its own HID++ channel and re-emits horizontal scroll only for the
  applications it recognises, so some apps (Discord for one) receive nothing.
  `auto` keeps the wheel in native HID reporting while `hscroll_fallback` is
  enabled, which makes Windows deliver ordinary horizontal wheel events that
  ThumbGlide can fold. `native` enforces it even with folding off; `keep`
  never touches the device. While enforced, Options+ thumb-wheel assignments do
  not apply. See [Troubleshooting](#troubleshooting).

The tray menu's **Thumb wheel priority** submenu switches `hscroll_fallback` without
opening the file: *Horizontal when possible* is `auto`, *Vertical always* is
`always`, and *Horizontal only* is `off`. The choice persists to the config.

Unknown keys and invalid values are rejected with a line number. The app watches
`config.conf` and applies a saved edit within about half a second; **Reload
config** in the tray menu forces it immediately. A half-written file is retried,
and an invalid edit leaves the previous settings running until it is fixed.

Log: `%LOCALAPPDATA%\ThumbGlide\thumbglide.log`.

## Command line

```
ThumbGlide.exe                 start the tray application (default)
ThumbGlide.exe --tray          same, explicit for the Run registry entry
ThumbGlide.exe --check         validate the configuration and exit
ThumbGlide.exe --diagnose      environment, config, hook, thumb wheel and autostart status
ThumbGlide.exe --console       run with console logging (Ctrl+C to stop)
ThumbGlide.exe --status        counters from the running instance
ThumbGlide.exe --pause [secs]  pause a running instance (0 resumes; default 30)
ThumbGlide.exe --quit          stop a running instance gracefully
ThumbGlide.exe --version
ThumbGlide.exe --help
```

`--check` and `--diagnose` are pipe-friendly; the tray mode detaches a console
that Windows created solely for it.

## Safety model

The Linux original refuses to leave the user without pointer control. The
Windows port keeps the same promises with different primitives:

- **Fail open.** If `SendInput` fails (for example, a higher-integrity foreground
  window), the original physical event is replayed unmodified.
- **The hook thread never injects.** Windows dispatches a low-level hook callback
  to the thread that installed the hook; calling `SendInput` from that thread
  blocks forever inside the input system. All injection happens on a dedicated
  worker thread, so the callback stays short and the process stays killable.
- **No capture.** Nothing is grabbed exclusively. If the process crashes,
  Windows removes the hook and native scrolling is untouched.
- **No loops.** Injected events are recognised by the injected flag and a private
  `dwExtraInfo` tag, so transformed input is never re-transformed.
- **Exceptions pass through.** Any failure inside the hook callback falls back to
  `CallNextHookEx`.
- **Self-healing.** Windows silently removes a low-level hook whose callback
  stops returning in time. A 10-second watchdog reinstalls the hook when the
  cursor moves while the callback has been silent for 30 seconds; an idle or
  keyboard-only session never triggers it.
- **Semantics preserved.** Only `WM_MOUSEWHEEL` and `WM_MOUSEHWHEEL` are touched;
  horizontal wheels, modifiers and high-resolution deltas are handled explicitly.

## Windows-specific limits

- **Elevated applications.** A non-elevated hook cannot inject wheel input into
  an elevated foreground window. Run ThumbGlide as administrator if you need
  acceleration in those apps. UAC/lock-screen secure desktops are never touched.
- **Raw Input games.** Games that read the mouse through Raw Input or
  DirectInput bypass the message layer, so their wheel is not transformed. This
  is the main reason a driver backend is on the roadmap.
- **No device identity at this layer.** `WH_MOUSE_LL` does not say which device
  produced an event, so precision-touchpad scrolling is accelerated too, and
  per-device enable lists are impossible without a different backend.
- **Vendor thumb-wheel ownership.** `thumbwheel` changes a setting stored in the
  mouse over Logitech's HID++ protocol. While it is enforced, Options+ per-app
  thumb-wheel assignments and gestures do not receive rotation. The setting is
  applied to the first HID++ device that exposes the thumb-wheel feature
  (direct or through a receiver slot); other mice keep whatever their vendor
  software configured.
- **Synthetic input is passed through.** Remote-desktop clients and automation
  tools that inject wheel events keep their own semantics.
- **Elevated hook chain.** Another product that swallows wheel events before
  ThumbGlide sees them wins; ordering between low-level hooks is not controllable.

## Troubleshooting

**The thumb wheel does nothing in some applications (Discord, for example).**

Logi Options+ does not hand the thumb wheel to Windows. It **diverts** the
wheel into Logitech's HID++ channel and re-emits horizontal scroll itself, only
for applications it recognises. An unrecognised app gets no horizontal event at
all, so neither native horizontal scrolling nor `hscroll_fallback` can work
there. `thumbwheel = auto` (the default, active whenever `hscroll_fallback` is
not `off`) switches the wheel back to native HID reporting at startup and
re-checks it while you are using the computer; `--status` shows the result as
`thumbwheel_state=native`. `--diagnose` prints the device's current mode
read-only, and `%LOCALAPPDATA%\ThumbGlide\thumbglide.log` records every switch.
If the log says `diverted` repeatedly, vendor software is re-asserting the
setting; `thumbwheel = keep` gives up the device, while leaving Options+ closed
(or its thumb-wheel assignment cleared) keeps it native.

**The thumb wheel scrolls sideways, but `hscroll_fallback` does nothing.**
Fixed in 0.2.1. Builds up to 0.2.0 ignored every event flagged
`LLMHF_INJECTED`, on the assumption that synthetic input is never the user's. It
is: Logitech Options+, Razer Synapse and precision-touchpad drivers all deliver
wheel input through `SendInput`, so on those devices *no* wheel event was ever
modelled, vertical or horizontal. Only packets carrying ThumbGlide's own
`dwExtraInfo` tag are ignored now. Confirm the running build in
`%LOCALAPPDATA%\ThumbGlide\thumbglide.log` (startup line includes
`hscroll_fallback=...`).

**The thumb wheel works in some apps but not others.**
Run `ThumbGlide.exe --status` while scrolling in the app that misbehaves:

- `folded` / `transformed` climb → the hook received the input and re-sent it.
  If the app still does not move, it is refusing injected wheel input, or it is
  elevated (a medium-integrity process cannot inject into a higher one; see the
  elevation note under *Windows-specific limits*).
- `driver_injected` climbs but `folded` stays flat → the driver sent the event
  as something other than a horizontal wheel (many vendor tools remap the thumb
  wheel per application).
- Nothing climbs → the wheel never produced a wheel event for that window.

`passed` also grows from ThumbGlide's own re-injections, so it is not a
per-gesture signal.

**With `hscroll_fallback = auto`, the thumb wheel does nothing in Firefox or another app.**
`auto` folds only when Windows positively reports that the surface cannot scroll
sideways. Firefox exposes no scroll state to Windows, and most custom-drawn
windows expose none either, so `auto` leaves those windows horizontal.
`--status` shows the last verdict as `hscroll_verdict=unknown`. Add the app to
`hscroll_fold_apps` (for example `hscroll_fold_apps = firefox`) to fold it
deliberately; this also folds wide pages in that app, because Windows cannot
distinguish them. `always` folds every app except `hscroll_apps`. The tray's
**Thumb wheel priority** submenu flips between `off`, `auto` and `always`
without editing the file.

If only some pages in that app scroll sideways — Google Sheets in Firefox is
the common case — add a title rule instead of folding the whole app:

```ini
hscroll_fold_apps = firefox
hscroll_keep_titles = - Google Sheets
```

The leading `- ` matches document tabs such as
`Budget - Google Sheets - Mozilla Firefox`, not the Sheets home page. The title
is read on a background timer, never in the hook. A tab switch is
picked up within about a second, so the first event immediately after switching
tabs may still use the previous page's decision.

`--diagnose` prints the Win32 and UI Automation verdicts for every visible
Chromium/Electron window, which is the quickest way to see why a page folded or
did not.

**A ThumbGlide entry in Task Manager says "Access is denied" when ended.**
Dead processes from a build older than 0.1.1 can stay in the process list after
they were force-killed inside the input system; the image has already exited, so
there is nothing left to terminate. They disappear on sign-out or restart.
`ThumbGlide.exe --diagnose` reports such leftovers as `control channel NOT
answering`. Starting 0.1.1 is not blocked by them.

**The leftovers are gone from Task Manager but files are still locked.**
Check which session they live in:

```powershell
qwinsta
tasklist /fi "imagename eq ThumbGlide.exe"
```

`tasklist` shows a session number per row. If it differs from your own (the
`session:` line in `--diagnose`), they belong to an orphaned session that Task
Manager does not display, and nothing in your session can terminate them. From
an elevated prompt, `rwinsta <id>` may reset that session; otherwise a restart
(`shutdown /r /t 0`, not "Shut down" with Fast Startup on) clears them.

If you only need the files back, Windows lets you rename an image that is still
mapped, so moving the locked folder aside unblocks the build:

```powershell
Move-Item .\artifacts\win-x64 "$env:TEMP\thumbglide-zombie\win-x64"
```

**`--quit` says "not running" but Task Manager shows a process.**
Same case: the process is already dead. Nothing is listening; restart to clear
the entry.

**`build.ps1` reports "file is being used by another process".**
A wedged 0.1.0 leftover still has the old binaries mapped. The script notices the
failed copy and retries once into a scratch tree under
`%TEMP%\thumbglide-build`, so you can keep working without a reboot. The normal
`bin\` output stays stale until you restart Windows and rebuild.

`-Publish` applies the same rule: if `artifacts\win-x64\ThumbGlide.exe` is
locked, it writes a timestamped sibling folder instead of leaving a half-copied
image. 0.1.1 was first published to `artifacts\win-x64-0.1.1` for exactly that
reason.

## Repository layout

```
src/ThumbGlide.Core/          pure model: estimator, profiles, transformer, config
src/ThumbGlide.App/           Win32 hook, injection, tray, logging, CLI
tests/ThumbGlide.Tests/       model and config tests (no Windows dependencies)
tests/ThumbGlide.Windows.Tests/ hook/injection smoke tests (interactive desktop)
docs/ARCHITECTURE.md           pipeline, model math, failure modes, driver roadmap
docs/COMPATIBILITY.md          application test matrix and manual test steps
docs/ROADMAP.md                checkpoints from prototype to per-device backend
```

## Attribution

The scrolling model, profile constants and product principles come from
[ScrollShift](https://github.com/scrollshift-dev/ScrollShift), which is MIT
licensed. See [NOTICE.md](NOTICE.md). This project is not affiliated with the
upstream project.

MIT licensed. See [LICENSE](LICENSE).

## Contributing

Bug reports, compatibility notes and focused pull requests are welcome. See
[CONTRIBUTING.md](CONTRIBUTING.md) for the build, test and hook-safety rules,
and [SECURITY.md](SECURITY.md) to report a vulnerability privately. Release
history is in [CHANGELOG.md](CHANGELOG.md).
