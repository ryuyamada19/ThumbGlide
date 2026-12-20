# Architecture

## Pipeline

```
physical mouse / precision touchpad
        ↓
Windows input stack
        ↓
WH_MOUSE_LL hook (global, per desktop session)
        ↓
event classifier
   ↙              ↘
everything else   WM_MOUSEWHEEL / WM_MOUSEHWHEEL
   ↓                      ↓
pass through        cadence estimator
                          ↓
                 acceleration multiplier
                          ↓
                 delivery planner
                   ↙            ↘
          whole detents      fine delta
                   ↘            ↙
                SendInput (tagged)
                          ↓
                foreground application
```

The hook is installed on the tray app's UI thread. Windows requires that thread
to pump messages; a blocked UI thread means hook timeouts, so the callback does
almost no work: a timestamp, a few floating-point operations, and one enqueue to
the injector worker (never `SendInput` itself; see *Injection and loop
prevention*).

With `hscroll_fallback` set, a horizontal event is first classified. `auto`
folds only when the focused surface is positively known to be vertical-only:
classic controls answer through `GetGUIThreadInfo` + `GetScrollInfo` on the
focus window and its ancestors, while Chromium/Electron windows answer through
a background UI Automation probe (see *Horizontal classification*). A wide page
therefore keeps horizontal scrolling, a narrow page folds, and a surface that
reports nothing (Firefox, most custom-drawn windows) stays horizontal. `always`
folds unconditionally. `hscroll_apps` exempts individual processes from either
mode; `hscroll_fold_apps` folds the named processes even when their verdict is
unknown. The tray menu's **Thumb wheel priority** submenu switches between the three
fallback modes at runtime, persisting the choice as `hscroll_fallback` without
rewriting the rest of the file. The delta is negated (right becomes down) and
delivered as a vertical wheel event, so it runs through the vertical estimator.

## Horizontal classification

Windows has three different answers for "can this surface scroll sideways?":

| Surface | Signal | Notes |
| --- | --- | --- |
| Classic Win32 controls | `GetScrollInfo(SB_HORZ/SB_VERT)` | Works on edit controls, list views and dialogs. Cheap enough to run on the hook. |
| Chromium / Electron | UI Automation `ScrollPattern` | No Win32 ranges. The largest scrollable element, clipped to the window, decides. |
| Firefox, most custom-drawn | none | No usable signal through Win32, UI Automation or MSAA. Stays unknown; `hscroll_fold_apps` is the deliberate override. |

`auto` folds only on a `Vertical` verdict. `Unknown` deliberately stays
horizontal: a wheel that does nothing is less annoying than one that hijacks a
page that does scroll sideways. `hscroll_fold_apps` is the user's explicit
exception for surfaces that cannot be classified: it folds the named processes
regardless of the verdict, and `hscroll_apps` still wins if both list a process.
Firefox is the canonical case — its accessibility tree has no `ScrollPattern`
and its scrollbars are not native, so a wide page and a narrow page look
identical to Windows. Folding Firefox therefore also folds its wide pages.
`hscroll_keep_titles` is the per-tab exception inside such an app: a title
substring match keeps horizontal input horizontal even when the process is in
`hscroll_fold_apps`. A background timer reads the foreground title with the
same 50 ms timeout and caches the result against the window handle, so the hook
only compares an integer; a tab switch is reflected within about a second.

The UI Automation probe runs on its own thread because a cross-process query can
take hundreds of milliseconds, and the hook must never wait. The hook reads a
per-window cache; a miss returns `Unknown` and queues a probe, so the first
event of a burst may stay horizontal while the rest fold. Answers are refreshed
after five seconds so navigation between a wide and a narrow page is picked up.
Chromium reuses a single window handle for every tab, so a title change is the
only cheap signal that the page changed: the sampler checks the foreground
window's title once a second and re-probes immediately when it differs. Titles
are read with `SendMessageTimeout` and a 50 ms timeout, so a hung page cannot
stall the probe. A watchdog disables the probe for the session if UI Automation
stops answering; horizontal input then simply stays horizontal. Querying
Chromium turns on that process's accessibility mode, which is why the probe is
limited to Chromium windows and can be turned off with `hscroll_probe = basic`.

## Why the message layer?

The Linux original sits below Wayland/X11 at evdev/uinput. Windows analogues:

| Layer | Capture | Can block? | Device identity | Games/raw input | Privilege |
| --- | --- | --- | --- | --- | --- |
| `WH_MOUSE_LL` | global wheel | yes | no | no | none |
| Raw Input (`WM_INPUT`) | global | no | yes | yes | none |
| Interception driver | device-level | yes | yes | yes | admin + driver install |
| HID filter driver | device-level | yes | yes | yes | signed driver |

v0.1 uses `WH_MOUSE_LL` because it needs no driver, no admin rights and no
reboot, and because its failure mode is excellent: if the process dies Windows
removes the hook automatically, and no device was ever grabbed. The cost is
device identity and Raw Input coverage, documented in
[COMPATIBILITY.md](COMPATIBILITY.md) and addressed in the roadmap.

## Velocity model

Ported from upstream ScrollShift. For each wheel packet:

```
actual_ms      = now - previous_timestamp
interval_ms    = actual_ms * 120 / packet_units      # normalize fine devices
instantaneous  = clamp((slow_ms - interval_ms) / (slow_ms - fast_ms), 0, 1)
filtered       = filtered + smoothing * (instantaneous - filtered)
multiplier     = min + filtered ^ curve_power * (max - min)
```

State resets to the profile minimum on the first packet, a direction reversal,
or a non-monotonic timestamp (suspend/resume, clock jump). Fractional remainders
never cross a direction reversal.

Profiles:

| Name | slow_ms | fast_ms | min | max | smoothing | curve |
| --- | --- | --- | --- | --- | --- | --- |
| precision | 420 | 55 | 0.70 | 2.0 | 0.30 | 1.20 |
| balanced | 420 | 45 | 1.00 | 4.0 | 0.38 | 1.00 |
| fast | 500 | 32 | 0.45 | 12.0 | 0.47 | 1.85 |
| aggressive | 520 | 28 | 0.40 | 16.0 | 0.55 | 1.65 |

## Delivery rules

Windows applications are inconsistent about fractional wheel deltas, so the
planner is deliberately conservative:

1. **Whole detents are separate 120-unit events.** A 4x flick on a 120-unit
   notch becomes four `MOUSEEVENTF_WHEEL` packets, not one 480-unit packet.
   Legacy applications that treat any positive delta as one notch then still
   receive four notches.
2. **Fractional remainders are carried** while whole detents are being emitted,
   so long fast spins do not drift.
3. **At the slow end**, if `fine_output = true` and the scaled packet is below
   one detent, the sub-detent delta is emitted immediately (e.g. 84 units for
   the precision profile). This preserves precision-touchpad feel. With
   `fine_output = false` the remainder accumulates until a whole notch exists,
   which is safest for old Win32 controls.
4. **High-resolution input** (delta below 120, as precision touchpads send) is
   normalized by cadence but delivered at its native granularity.
5. **Output is capped** at 64 events per input packet; pathological input is
   clamped rather than allowed to run past the buffer.

## Native thumb-wheel reporting

`WH_MOUSE_LL` can only accelerate wheel input that the system actually
receives. A Logitech thumb wheel does not necessarily deliver any: Logi Options+
puts the mouse's HID++ `0x2150 ThumbWheel` feature into *diverted* reporting, so
rotation is sent to Logitech's channel instead of Windows, and Options+ re-emits
horizontal scroll only for applications it recognises. Discord is one of the
apps it does not recognise; with the wheel diverted, no wheel event exists for
the hook to see, so no folding or acceleration can happen.

`thumbwheel = auto` (used whenever `hscroll_fallback` is not `off`) asks the
device for native reporting instead:

1. Enumerate HID top-level collections, keep usage page `0xFF43` (Logitech's
   HID++ vendor collection) with an input report of at least 7 bytes.
2. Open it read-write and probe device indices `0xFF` (direct/BLE) and `1..6`
   (Bolt/Unifying receiver slots) for feature `0x2150`.
3. Read its status (function 1): mode `0` is native, `1` is diverted; bit 0 of
   the next byte is the direction flag.
4. If diverted, set function 2 to native while preserving that direction flag,
   then read the status again to confirm the device accepted it.

The setting is stored in the mouse, so it survives program restarts. A
background guard repeats the check every 15 seconds while the user is active —
and only then, so a wireless mouse is not woken just to be asked — because
Options+ re-asserts its setting when it starts or the device reconnects. Every
transition is logged. Nothing about this path is allowed to affect the hook: an
absent device, a missing feature, a denied handle or an unreadable reply ends
the check and leaves the wheel exactly as vendor software left it.

Implementation: `HidppThumbWheel.cs` (transport and feature calls),
`ThumbWheelGuard.cs` (policy, activity gating, logging).

## Injection and loop prevention

Injection runs on a dedicated worker thread, never on the thread that installed
the hook. This is not a performance detail; it is a correctness requirement.
Windows dispatches a low-level hook callback to the thread that installed the
hook, so if that same thread calls `SendInput`, the input system has to wait for
the callback to return before the injection can complete — and the callback is
waiting for the injection. The thread is stuck inside win32k, the process cannot
be terminated, and it holds every kernel object it owns (including the old
single-instance mutex). The callback therefore only computes a packet and
enqueues it; the worker performs the `SendInput`.

Every output packet carries `dwExtraInfo = 0x53485701`. The hook passes through
events carrying that tag, and nothing else. The tag matters twice: the injected
event still travels through the hook chain (on the hook thread, which is free to
process it), and the tag is the only reliable way to recognise our own output.

`LLMHF_INJECTED` deliberately does *not* disqualify an event. Mouse vendor
software (Logitech Options+, Razer Synapse, ...) and precision-touchpad drivers
deliver wheel input by calling `SendInput` themselves, so every scroll from those
devices arrives "injected" with an empty `dwExtraInfo`. Filtering on the flag
makes ThumbGlide silently inert on exactly those devices — including the
horizontal thumb wheels that need `hscroll_fallback` most. Foreign synthetic
wheel input is therefore modelled like physical input; the tag keeps that from
feeding back into our own packets.

The queue is bounded (256 packets). If it is saturated the packet is dropped and
the original event is passed through instead, so the fail-open path never
depends on the worker keeping up.

## Failure modes

| Failure | Behaviour |
| --- | --- |
| `SendInput` returns 0 (UIPI, desktop switch) | worker replays the original, untransformed delta; rate-limited log |
| Injection queue full | original event passed through |
| Hook callback throws | exception logged; `CallNextHookEx` |
| Process crashes or is killed | Windows removes the hook; native scrolling |
| Hook install fails | tray app reports the error and exits |
| Invalid config | defaults are used; warning balloon and log entry |
| Invalid config saved while running | previous settings keep running; retried, then warning balloon |
| Config write fails during tray change | runtime change still applies; warning balloon |
| Non-monotonic clock | estimator resets to the profile floor |
| HID++ thumb wheel absent | native-mode check is a no-op; vendor behaviour stays |
| HID++ mode change rejected | state logged as `diverted`; retried on the next active check |
| HID++ read/write fails | handle is abandoned and reopened by the next check |
| Another instance running | it is asked to show its tray icon; the new process exits |
| Leftover wedged process | ignored: the control channel only trusts an answer |
| Hook silently removed after a callback timeout | a 10 s watchdog reinstalls it once the cursor moves; no restart needed |
| UI thread blocked | Windows may silently drop the hook; the watchdog repairs it afterwards |

`SendInput` failure is the important case: because injection happens first and
the hook returns `1` only after injection succeeds, a blocked injection never
eats the user's physical event.

## Threading and state

- The hook, transformer, tray menu and config reload all run on the UI thread.
  No locks are needed on the hot path.
- The menu tree is built by `TrayMenu.Create` from a `TrayMenuHandlers` record of
  callbacks, so the real tree can be constructed without a tray icon, hook or
  message loop. `MenuAccessibility.Problems` audits every item for an access
  key, a unique key within its level, an accessible name and a description; the
  Windows tests assert the shipped menu is clean and that the audit reports
  injected defects.
- A `FileSystemWatcher` only schedules a debounced timer; the timer marshals the
  actual read and parse back onto the UI thread, so the watcher never touches
  service state. Saves are debounced for 400 ms, a partial or invalid file is
  retried three times at 250 ms, and writes made by the tray itself are ignored
  for 1.5 s so changing a setting does not reload it back over the live state.
  The retry, unchanged-text and suppression state machine lives in
  `ConfigReloadTracker` in Core and is unit-tested with an injected clock.
- A second, dedicated thread performs every `SendInput`. The hook callback only
  enqueues, because injecting from the hook thread deadlocks inside the input
  system (see above).
- A third background thread answers control-channel requests (`--quit`, second
  launch) and marshals them onto the UI thread.
- A fourth background thread keeps the thumb wheel in native reporting (see
  above). It sleeps while the session has been idle for a minute, so HID++
  polling never keeps a wireless mouse awake by itself.
- The transformer keeps independent vertical and horizontal estimators and
  carry state, and each axis has its own profile (`profile` and
  `hscroll_profile`), so a fast thumb-wheel burst cannot accelerate the main
  wheel and a gentler thumb-wheel curve does not slow the main wheel down.
  Folding horizontal into vertical changes only the output axis; the input
  still uses the horizontal profile and estimator.
- A 10-second `System.Windows.Forms.Timer` feeds the hook watchdog. The hook
  callback records `Environment.TickCount64` on every event; the timer polls
  `GetCursorPos` and asks `HookWatchdog` (Core, unit-tested) whether cursor
  movement has continued while the callback has been silent for 30 seconds.
  Cursor movement is the trigger because keyboard-only input would otherwise
  look like a dead hook. A reinstall is rate-limited to once a minute.
- A 1-second pause timer only tracks the remaining time and the menu label; the
  hook itself is disabled by applying the live config with `enabled=false`, so
  the saved `enabled` value and the config file are untouched.
- `--console` runs the same service on a hidden form's message loop; the tray
  icon is not created.

## Single instance and control channel

Instances talk over the named pipe `ThumbGlide.Control.v1`. A launch pings the
pipe; an acknowledgement means another instance is alive, so the new process
asks it to show its balloon and exits. `--quit` sends `QUIT` and gets the reply
before reporting success.

The server's handler returns a reply line, which defaults to `OK`. `--pause`
sends `PAUSE <seconds>` (0 resumes) and the handler marshals it onto the UI
thread, so the tray menu and the command line share one pause path. `--status`
uses the reply to return one `key=value` line of counters (`transformed`,
`folded`, `driver_injected`, `passed`, `suppressed`, `failed`,
`hook_reinstalls`, `hook_age_ms`) plus the active profiles, the configured
`thumbwheel` policy and the guard's observed `thumbwheel_state`. Because the
counters are read from the control thread while the hook thread increments them,
they are diagnostic snapshots, not a consistent transaction.

A mutex would be the obvious alternative, but a process that dies while wedged
in kernel mode keeps its handles — and therefore keeps the mutex owned — so
every later launch would refuse to start. The pipe is only trusted when it
answers, which makes a stale process harmless.

`--diagnose` also counts processes with our image name and reports them split by
session. Task Manager only lists the current session, so an orphaned session's
dead entries are invisible there while still holding the old binaries' file
mappings; the session split makes that visible instead of looking like a live
instance.

## Storage

| Item | Path |
| --- | --- |
| Config | `%APPDATA%\ThumbGlide\config.conf` |
| Log | `%LOCALAPPDATA%\ThumbGlide\thumbglide.log` (rotated at 2 MB) |
| Autostart | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `ThumbGlide` |

Tray edits rewrite only the affected key so user comments and unknown-but-valid
formatting survive. Unknown keys are rejected at parse time.

On first run after the 0.6.0 rename, a `%APPDATA%\ScrollShift\config.conf`
from the old build is copied to the new location if the new file does not
exist, and a `ScrollShift` Run value is moved to `ThumbGlide` so autostart keeps
working. The old directories are otherwise left untouched.

## Future backends

- **Interception driver** — device-level capture and injection, per-device
  selection, Raw Input games. Needs driver installation and admin; a
  substantially different safety story, hence a separate optional backend.
- **HID filter driver** — closest structural equivalent to evdev/uinput, and the
  only way to get true per-device transforms inside games, but requires a
  signed driver and a much heavier release pipeline.
- **Raw Input correlation** — cannot block, but can attribute packets to devices
  for diagnostics and for deciding whether to transform the corresponding hook
  event. A pragmatic middle step for per-device enable lists.
