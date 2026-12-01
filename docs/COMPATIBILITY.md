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
| Win32 `INPUT` layout | verified | 40 bytes on x64, 28 on x86 |
| Graceful `--quit` and second-launch notification | expected | manual check after restart |
| Process can be terminated while the hook is live | expected | manual check after restart |
| Real wheel feel in applications | untested | requires manual dogfooding |
| HID++ thumb-wheel discovery and mode switch | verified | `--diagnose` reads the device; the guard switched a diverted wheel to native and Discord accepted its scroll |

## Application matrix

| Application | Expectation | Status |
| --- | --- | --- |
| Chrome / Edge (Chromium) | fractional deltas accumulate smoothly; whole-detent bursts animate | untested |
| Firefox | fractional deltas accumulate; should match Chromium | untested |
| VS Code / Electron | same Chromium behaviour | untested |
| Windows Terminal | wheel lines; sub-detent output may need `fine_output = false` | untested |
| File Explorer | shell list view; whole detents safest | untested |
| Notepad / classic Win32 edit | integer line scrolling; `fine_output = false` recommended for `precision`/`fast`/`aggressive` | untested |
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
| Games using Raw Input | bypasses the message layer | known limit |
| Elevated foreground windows | injection blocked unless ThumbGlide runs elevated | known limit |
| RDP / Parsec / automation-injected wheel | passed through unmodified | known limit |
| UAC prompt / lock screen | different secure desktop; hook does not run | known limit |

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

If a specific app ignores or over-scrolls fine deltas, set
`fine_output = false`, reload config, and record the result here.
