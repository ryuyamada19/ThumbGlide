# Compatibility

This matrix tracks what has actually been measured, not what should work.

Verification levels:

- **verified** — covered by an automated test on this machine.
- **expected** — the mechanism should work, but nobody has measured the feel.
- **untested** — no evidence either way.
- **known limit** — a documented architectural limitation.

## Automated evidence

| Area | Status | Evidence |
| --- | --- | --- |
| Velocity estimator and profile bounds | verified | `tests/ThumbGlide.Tests` (10 cases) |
| Transformer delivery, carry, reversal, capacity, determinism | verified | `tests/ThumbGlide.Tests` (12 cases) |
| Config parsing and key-preserving updates | verified | `tests/ThumbGlide.Tests` (29 cases) |
| Config reload state (unchanged text, retry budget, self-write suppression) | verified | `tests/ThumbGlide.Tests` (5 cases) |
| Hook watchdog decision (missing hook, idle mouse, fresh/stale callback, first callback, future clock) | verified | `tests/ThumbGlide.Tests` (6 cases) |
| Reinstalling a live hook without losing the service | verified | `tests/ThumbGlide.Windows.Tests` |
| Pause command parsing (`PAUSE`, `PAUSE 0`, bounds, prefix rejection) | verified | `tests/ThumbGlide.Windows.Tests` |
| Horizontal fold policy (`off` / `auto` / `always`, `hscroll_apps`, `hscroll_fold_apps`) | verified | `tests/ThumbGlide.Tests` (6 cases) |
| Window-title keep rules (`hscroll_keep_titles`) | verified | `tests/ThumbGlide.Tests` (2 cases) |
| Win32 scrollability verdicts and window metadata | verified | `tests/ThumbGlide.Windows.Tests` |
| UI Automation sampler never blocks the hook | verified | cache-miss test in `tests/ThumbGlide.Windows.Tests` |
| A window title change re-probes the cache | verified | title-change test in `tests/ThumbGlide.Windows.Tests` |
| Low-level hook installation in this session | verified | `tests/ThumbGlide.Windows.Tests` |
| Hook observes wheel packets | verified | synthetic wheel event observed by the hook |
| Injected input is not re-transformed | verified | `TransformedPackets == 0` for tagged synthetic input |
| `SendInput` accepts wheel packets | verified | smoke test |
| Injection happens off the hook thread | verified | injector queue test fails if it runs inline |
| Fail-open replays the original delta when injection fails | verified | fake-sender test |
| Tray thumb-wheel priority switch | expected | menu action re-applies the model and persists `hscroll_fallback`; persistence is unit-tested, the click is manual |
| Temporary pause (`--pause`, tray **Pause** submenu) | verified | `--pause 8` showed `enabled=false`, then `enabled=true` after expiry; `--pause 0` resumed early |
| Menu audit flags missing names, descriptions and duplicate keys | verified | negative test in `tests/ThumbGlide.Windows.Tests` |
| Tray menu accessibility (unique access keys, names, descriptions, checked state) | verified automatically | menu audit in `tests/ThumbGlide.Windows.Tests`; a manual screen-reader pass is still open |
| Win32 `INPUT` layout | verified | 40 bytes on x64, 28 on x86 |
| Graceful `--quit` and second-launch notification | expected | manual check after restart |
| Process can be terminated while the hook is live | expected | manual check after restart |
| Real wheel feel in applications | untested | requires manual dogfooding |
| HID++ thumb-wheel discovery and mode switch | verified | `--diagnose` reads the device; the guard switched a diverted wheel to native and Discord accepted its scroll |

## Application matrix

| Application | Expectation | Status |
| --- | --- | --- |
| Edge, 2400 px wide test page (`auto`, `uia`) | `win32=unknown uia=horizontal`, so the thumb wheel keeps horizontal | verified 2026-11-30 with `--diagnose` |
| Edge, tall word-wrapped test page (`auto`, `uia`) | `win32=unknown uia=vertical`, so the thumb wheel folds | verified 2026-11-30 with `--diagnose` |
| OpenCode (Electron) | Chromium mechanism; narrow editor surface reports vertical | verified 2026-11-30, `uia=vertical` |
| Discord (Electron), narrow channel | Chromium mechanism; folds despite tiny horizontally scrollable labels | verified 2026-11-30, `uia=vertical` |
| Chrome / Edge (Chromium) | fractional deltas accumulate smoothly; whole-detent bursts animate | expected; classification verified, feel not measured |
| Firefox | fractional deltas accumulate; should match Chromium | expected; fold via `hscroll_fold_apps = firefox` verified manually |
| VS Code / Electron | same Chromium behaviour | expected; Electron mechanism verified in OpenCode and Discord |
| Windows Terminal | wheel lines; sub-detent output may need `fine_output = false` | untested |
| File Explorer | shell list view; whole detents safest | expected; Win32 probe verified with a WinForms text box |
| Notepad / classic Win32 edit | integer line scrolling; `fine_output = false` recommended for `precision`/`fast`/`aggressive` | expected; Win32 mechanism verified |
| WPF / WinUI 3 apps | pixel or fractional scrolling; should accept fine deltas | untested |
| PDF viewers (Acrobat, SumatraPDF) | often clamp or animate per event; watch for jumpiness | untested |
| Microsoft Word / Office | line-based zoom and scroll; Ctrl+wheel passthrough is important | untested |
| Precision touchpad | accelerated by design in v0.1; no per-device filter | known limit |
| High-resolution wheel (delta < 120) | scaled at native granularity | untested on hardware |
| Horizontal tilt wheel | transformed by an independent estimator | untested on hardware |
| Logitech MX Master thumb wheel with Options+ | diverted by Options+; `thumbwheel = auto` restores native reporting | verified manually |
| Discord / Electron apps with a thumb wheel | needs native reporting; Options+ emits nothing there | verified manually |
| Chromium / Electron under `hscroll_fallback = auto` | wide pages keep horizontal scrolling, narrow pages fold; tab switches are picked up within a second | verified manually (Edge wide and narrow tabs, Discord) |
| Firefox under `hscroll_fallback = auto` | exposes no scroll signal, so it stays horizontal; `hscroll_fold_apps = firefox` folds it, including wide pages | verified manually |
| Google Sheets in Firefox with `hscroll_keep_titles = - Google Sheets` | keeps horizontal scrolling while other Firefox pages still fold | verified manually with a title-matched wide test page |
| First Chromium probe after a cold start | Chromium builds its accessibility tree lazily; one probe may answer `unknown`, and that wheel burst stays horizontal until the retry or the foreground warm-up lands | known limit |
| Games using Raw Input | bypasses the message layer | known limit |
| Elevated foreground windows | injection blocked unless ThumbGlide runs elevated | known limit |
| RDP / Parsec / automation-injected wheel | passed through unmodified | known limit |
| UAC prompt / lock screen | different secure desktop; hook does not run | known limit |

## Tray and keyboard access

ThumbGlide is tray-only by design, so the shell's notification-area keyboard
path is the primary non-mouse route:

- **Win+B** focuses the notification area. Arrow keys select the ThumbGlide
  icon; **Enter** or **Space** opens its menu, and **Shift+F10** opens the same
  context menu.
- Every item has a unique access key within its menu level (`Enabled` E,
  `Profile` F, `Thumb wheel priority` W, `Pause` P, ...) and a non-empty
  accessible name and description. `tests/ThumbGlide.Windows.Tests` builds the
  real menu through `TrayMenu.Create` and audits it; the original build had
  `Profile`/`Pause` and `Thumb wheel priority`/`Start with Windows` sharing
  keys, which the audit now prevents.
- The **Pause** submenu offers 30 seconds, 5 minutes and 1 hour, plus **Resume
  now**; its label counts the remaining time. `--pause [seconds]` (0 resumes)
  and `--quit` provide a terminal route for automation and assistive tools.
- The inactive icon carries a diagonal slash, so the paused state is not
  conveyed by color alone. Tray text names the profile and the state.
- A screen-reader pass (Narrator or NVDA) has **not** been recorded yet. If you
  use one, please report the result in an issue.

## Manual test procedure

Use a document or page long enough to make traversal obvious.

1. **Transparency.** With `balanced` and slow, single notches, scrolling should
   feel native. Nothing should move when the wheel is still.
2. **Acceleration.** Spin quickly in one direction. Travel per second should
   rise clearly and stop rising at the profile ceiling.
3. **Reversal.** Spin fast, then reverse. Acceleration must drop immediately;
   the first reversed notch should feel slow and precise.
4. **Pause.** Spin fast, wait a second, scroll again. Acceleration should restart
   from the floor.
5. **Modifiers.** Ctrl+wheel should zoom normally with the default
   `ctrl_wheel = passthrough`. Set `accelerate` and confirm the difference.
6. **Horizontal.** Tilt the wheel (or Shift+wheel where the app converts it).
   Vertical acceleration must not leak into horizontal state.
7. **Thumb-wheel fallback.** Set `hscroll_fallback = auto` and
   `hscroll_probe = uia`, reload, and scroll with a horizontal thumb wheel in a
   word-wrapped editor (vertical only): it must scroll vertically, right mapping
   to down. Then try a wide spreadsheet or unwrapped editor: horizontal
   scrolling must stay horizontal. In Chromium/Electron, test a wide page and a
   narrow page in the same window; the first must stay horizontal and the second
   must fold. Switch between those two tabs without leaving the window: the next
   wheel burst must follow the new tab within about a second, not keep the old
   axis for the cache lifetime. `--diagnose` prints `win32=` and `uia=` verdicts
   for visible Chromium windows, and `--status` shows the last
   `hscroll_verdict`. Firefox exposes no scroll state and stays horizontal under
   `auto`; add it to `hscroll_fold_apps` to fold it deliberately (wide Firefox
   pages fold too, because Windows cannot distinguish them). A Chromium app that
   is classified wrongly can be exempted with `hscroll_apps`. Set `always` and
   confirm the wheel scrolls vertically even in a browser.
8. **Thumb-wheel smoothness.** Set `hscroll_profile = precision` and reload. A
   fast thumb-wheel spin must stay near 2x instead of the main profile's ceiling,
   while the vertical wheel keeps `profile`. `--check` prints both rates.
9. **Native thumb-wheel reporting.** With `hscroll_fallback` set (so `auto`
   applies) start the app and run `ThumbGlide.exe --diagnose`: the `thumbwheel`
   line must read `native (...)`, and `--status` must include
   `thumbwheel_state=native`. Scroll the thumb wheel in Discord: it must scroll.
   Set `thumbwheel = keep`, reload, and confirm the device mode is no longer
   changed (`--diagnose` may report `diverted` again).
10. **Counters.** With the tray running, `ThumbGlide.exe --status` must show the
    active profiles and counters that grow while scrolling (`folded` only for the
    thumb wheel with a fallback mode enabled).
11. **Failure path.** Exit from the tray menu. Scrolling must be immediately
    native. Kill the process with Task Manager and confirm the same.
12. **Elevated target.** Try an elevated window without and with the app running
    as administrator.
13. **Log.** `%LOCALAPPDATA%\ThumbGlide\thumbglide.log` should contain no
    repeating injection failures during normal use.
14. **Shutdown.** Run `ThumbGlide.exe --quit`. The tray icon must disappear and
    the process must leave the task list immediately.
15. **Killability.** Start the app, scroll a few times, then end the task from
    Task Manager. It must disappear at once; a lingering entry means the hook
    thread injected (a 0.1.0 regression).
16. **Second launch.** Start the app again; the running instance should show a
    balloon and the second process should exit instead of adding a tray icon.
17. **Temporary pause.** Open **Pause > For 30 seconds**. The tray icon must dim
    (and gain a slash), `--status` must print `enabled=false`, and acceleration
    must return after about 30 seconds without changing the saved `enabled`
    value. Repeat with `ThumbGlide.exe --pause 8`, then `--pause 0` to resume
    early. The `Pause > Resume now` label should count down while paused.
18. **Watchdog.** Move the mouse for a minute while the tray runs;
    `--status` must keep `hook_reinstalls=0` and a small `hook_age_ms`. The
    replacement path itself is covered by the Windows smoke test; a real
    silently-removed hook is repaired the next time the cursor moves.
19. **Accessibility.** Press Win+B, select the ThumbGlide icon, and open the menu
    with the keyboard. Every item must be reachable and announced by name;
    record the screen reader and Windows build here when that pass is done.

If a specific app ignores or over-scrolls fine deltas, set
`fine_output = false`, reload config, and record the result here.
