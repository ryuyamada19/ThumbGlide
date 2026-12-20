# Roadmap

## 0.6.1 — Hardening and release tooling

- [x] Hook watchdog: a 10-second cursor-movement check reinstalls a hook that
      Windows silently removed, with a once-a-minute limit and `--status`
      counters
- [x] Temporary pause from the tray (**30 seconds / 5 minutes / 1 hour /
      Resume now**) and from the command line (`--pause [seconds]`), without
      changing the saved `enabled` value
- [x] Accessible tray menu (unique access keys, accessible names and
      descriptions) and an inactive icon that is slashed as well as recolored
- [x] Tag-driven release workflow: verifies the tag against
      `Directory.Build.props`, builds, tests, publishes, checksums, extracts the
      changelog and creates or updates the GitHub release
- [x] Real Chromium classification evidence for wide and tall Edge pages,
      Discord and OpenCode; first-probe limitation documented
- [x] GitHub Actions workflow builds the solution and runs the core tests on
      every push and pull request
- [x] Config reload state machine extracted from the tray and covered by 5 unit
      tests
- [x] winget portable manifest and a per-user installer script
- [x] Issue/PR templates, code of conduct, Dependabot and a README banner

## 0.6.0 — Renamed to ThumbGlide

- [x] Product, namespaces, assemblies, solution, executable and config class
      renamed from ScrollShift to ThumbGlide; upstream attribution preserved
- [x] Existing `%APPDATA%\ScrollShift\config.conf` is copied to
      `%APPDATA%\ThumbGlide\config.conf` on first run
- [x] A pre-rename autostart Run value is migrated to `ThumbGlide`

## 0.5.5 — Config auto-reload

- [x] A `FileSystemWatcher` on `config.conf` applies saved edits without the
      **Reload config** menu item
- [x] Saves are debounced, partial writes are retried, and an invalid edit keeps
      the previous settings running with a tray balloon
- [x] The app's own tray writes are suppressed so a priority switch does not
      reset acceleration state
- [x] Test: reload debounce and self-write suppression (5 core cases)

## 0.5.4 — Per-tab keep rules

- [x] `hscroll_keep_titles = - Google Sheets, Google Docs` keeps horizontal
      scrolling in windows whose title matches, even when the process is in
      `hscroll_fold_apps`
- [x] Titles are read on a background timer with a 50 ms timeout and cached
      against the window handle; the hook only compares an integer
- [x] Test: title substrings match case-insensitively and keep spaces

## 0.5.3 — Tray switch for thumb-wheel priority

- [x] **Thumb wheel priority** submenu with *Horizontal when possible* (`auto`),
      *Vertical always* (`always`) and *Horizontal only* (`off`)
- [x] The choice applies immediately, persists as `hscroll_fallback` and keeps
      user comments in the config file
- [x] Test: tray priority values round-trip through the config document

## 0.5.2 — Fold overrides for unclassifiable apps

- [x] `hscroll_fold_apps = app1, app2` forces vertical folding in named
      processes while folding is enabled, for surfaces Windows cannot classify
- [x] `hscroll_apps` still wins when a process appears in both lists
- [x] Firefox documented as the canonical case: its accessibility tree has no
      `ScrollPattern` and its scrollbars are not native, so `auto` cannot tell a
      wide page from a narrow one; `hscroll_fold_apps = firefox` is the
      deliberate trade
- [x] Tests: config parsing and policy precedence for the fold list

## 0.5.1 — Tab-switch freshness

- [x] Re-probe a Chromium window when its title changes, so switching tabs in
      one window no longer keeps the previous axis for the five-second cache
      lifetime
- [x] Read window titles with `SendMessageTimeout` and a 50 ms timeout, so a
      hung page cannot stall the probe
- [x] Tests: title-change decision and a live sampler refresh

## 0.5.0 — Horizontal-first thumb wheel

- [x] `hscroll_fallback = auto` now folds only on positive evidence that the
      surface cannot scroll sideways; unknown surfaces (Firefox, custom-drawn)
      stay horizontal instead of being hijacked
- [x] Chromium/Electron detection through a background UI Automation
      `ScrollPattern` probe with a per-window cache, five-second refresh and a
      watchdog; the hook only reads the cache and never blocks
- [x] `hscroll_probe = uia | basic` and `hscroll_apps = ...` escape hatches
- [x] `--status` fields (`hscroll_probe`, `hscroll_verdict`,
      `hscroll_probe_state`) and a `--diagnose` table of visible Chromium
      windows
- [x] Tests: policy matrix, config parsing, Win32 verdicts, non-blocking cache

## 0.4.0 — Native thumb-wheel reporting

- [x] `thumbwheel` config key (`auto`/`native`/`keep`): `auto` enforces native
      HID reporting whenever `hscroll_fallback` is enabled
- [x] HID++ 2.0 transport for feature `0x2150 ThumbWheel` over the vendor HID
      collection (direct devices and receiver slots), read-write, fail-open
- [x] Background guard re-asserts native mode while the user is active, which
      survives Options+ restarting or the mouse reconnecting
- [x] Read-only `--diagnose` line and `thumbwheel` / `thumbwheel_state` fields
      in `--status`
- [x] Restores thumb-wheel scrolling in applications Options+ does not recognise
      (Discord verified)
- [x] Tests: parsing and policy matrix for `thumbwheel`

## 0.3.0 — Per-axis tuning and diagnostics

- [x] `hscroll_profile` (`same` by default): a free-spinning thumb wheel can use
      the gentler `precision` curve while the main wheel keeps `profile`
- [x] Folded horizontal input uses the horizontal profile and its own estimator,
      so a thumb-wheel burst no longer accelerates the vertical wheel
- [x] `--status`: counters from the running instance (`transformed`, `folded`,
      `driver_injected`, `passed`, `suppressed`, `failed`)
- [x] Tests: config parsing for the new key, isolated control-channel pipes,
      status payload round-trip

## 0.2.1 — Driver-injected input

- [x] Recognise our own re-injection by tag only, instead of skipping every
      `LLMHF_INJECTED` event
- [x] Model wheel input from vendor drivers (Logitech, Razer, touchpads), which
      `SendInput` their scrolling with an empty `dwExtraInfo`
- [x] Windows smoke tests: tagged output bypasses the model, untagged injected
      input is transformed, driver-injected horizontal input folds to vertical

## 0.2.0 — Thumb-wheel fallback

- [x] Optional `hscroll_fallback` config key (`off`/`auto`/`always`): horizontal
      wheel input becomes vertical scrolling when the focused window cannot
      scroll sideways, or unconditionally
- [x] Conservative detection (focus window + ancestors must expose a real
      vertical scroll range and no horizontal one)
- [x] Windows smoke test for the scroll-range heuristic

## 0.1.1 — Deadlock fix

- [x] Move every `SendInput` call to a dedicated worker thread
- [x] Keep the hook callback non-blocking; bound the injection queue and fail open
- [x] Replace mutex-based single instance with a control channel that only trusts
      a live answer
- [x] Add `--quit` for graceful shutdown
- [x] Second launch notifies the running instance instead of showing a modal
- [x] Report wedged leftovers from earlier builds in `--diagnose`
- [x] Regression test that injection never runs on the calling (hook) thread

## 0.1 — Foundation

- [x] Port the upstream velocity model and four acceleration profiles
- [x] Unit-test estimator, transformer, delivery rules and config
- [x] `WH_MOUSE_LL` capture with `SendInput` re-emission
- [x] Tagged injection and injected-event passthrough (no feedback loops)
- [x] Fail-open on injection failure, callback exceptions and process death
- [x] Whole-detent chunking plus optional fine sub-detent output
- [x] Tray app, profiles, pause, config reload, log, autostart
- [x] `--check`, `--diagnose`, `--console` diagnostics
- [x] Single-instance mutex and private-console detachment
- [x] Windows smoke tests for hook installation, delivery and injection

## Next — 0.6.2 / 0.7 (current)

- [ ] Finish the application matrix in `COMPATIBILITY.md`: Windows Terminal,
      Microsoft Word, PDF viewers, WPF/WinUI 3 and File Explorer feel. Edge
      (wide and tall), Discord, OpenCode, Firefox and the Logitech thumb wheel
      are already recorded.
- [ ] Session lock/unlock, RDP reconnect and desktop-switch behaviour.
- [ ] Stress test: synthetic wheel flood, 24-hour soak, multiple mice.
- [ ] Verify fail-open when the process is suspended or starved.
- [ ] Diagnostics bundle (`--diagnose bundle.zip`) for support reports.
- [ ] Decide whether `fine_output` should be per-profile rather than global.
- [ ] General per-application exclusion list (foreground process passthrough),
      separate from the `hscroll_apps` horizontal override.
- [x] Automated tray-menu accessibility audit: unique access keys, accessible
      names and descriptions, checked state (4 Windows tests; fixed the
      `Profile`/`Pause` and `Thumb wheel priority`/`Start with Windows` key
      collisions and three missing descriptions)
- [ ] Screen-reader pass (Narrator or NVDA) over the tray menu — the only
      accessibility step a test cannot cover.
- [ ] Submit the validated 0.6.1 manifest to
      [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs).
- [ ] Collect latency and CPU baselines during long scrolling sessions.
- [ ] Tune delivery (event chunk size, carry policy) only where measurements
      justify it; profile constants stay frozen.

## Later

### Per-device backend (optional)

- [ ] Evaluate Interception driver: per-device capture, Raw Input games,
      per-device enable list
- [ ] Evaluate Raw Input correlation as a no-driver middle step for attributing
      wheel packets to devices
- [ ] Keep the user-mode backend as the default and the safe fallback
- [ ] Document the driver's security/permission story separately

### 1.0 — Distribution

- [x] Release checksums (shipped with the tag-driven release workflow in 0.6.1)
- [ ] Signed self-contained binary
- [ ] Installer with per-user and per-machine options
- [ ] Update path with signature verification
- [ ] First-run onboarding and profile preview
- [ ] Reproducible CI builds (byte-identical output across machines)
- [ ] User documentation site

## Non-goals

- Momentum or animation for its own sake. Acceleration is the product; smoothing
  is only acceptable when it improves responsiveness.
- Kernel driver by default. The user-mode hook must remain a safe, driver-free
  path even after a device-level backend exists.
- Per-internal-constant configuration. Expose user concepts (profile, pause,
  compatibility mode), not tuning knobs.
