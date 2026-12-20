# Changelog

All notable changes are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## Unreleased

### Added

- Automated tray-menu accessibility audit (`TrayMenu.Create` and
  `MenuAccessibility.Problems`) with four Windows tests covering unique access
  keys, accessible names and descriptions, checked state, and the audit's own
  failure reporting.

### Fixed

- Tray menu access-key collisions: `Profile` and `Pause` both used P, and
  `Thumb wheel priority` and `Start with Windows` both used W. The keys are now
  `Pro&file`, `&Pause`, `Thumb &wheel priority` and `&Start with Windows`.
- The Profile, Thumb wheel priority and Pause submenu parents had no
  `AccessibleDescription`.

### Changed

- Tray menu construction moved from `TrayApplication` into `TrayMenu`, with
  callbacks passed through `TrayMenuHandlers`, so tests build the real menu tree
  without a tray icon, hook or message loop.

## 0.6.1 - 2026-11-30

### Added

- Hook watchdog: a 10-second check reinstalls the low-level hook when the
  cursor moves but the callback has been silent for 30 seconds. This recovers
  from the hook Windows silently removes after a callback timeout. `--status`
  reports `hook_reinstalls` and `hook_age_ms`.
- Temporary pause: **Pause > For 30 seconds / 5 minutes / 1 hour / Resume now**
  in the tray, and `ThumbGlide.exe --pause [seconds]` (0 resumes) against a
  running instance. Pausing never changes the saved `enabled` value.
- Tag-driven release workflow: it verifies the tag against
  `Directory.Build.props`, builds, runs the core tests, publishes the
  self-contained executable, writes a SHA-256 file, extracts the matching
  `CHANGELOG.md` section and creates or updates the GitHub release.
- Accessible tray menu: unique access keys, accessible names and descriptions,
  a pause label that counts down, and an inactive icon with a diagonal slash so
  state is not conveyed by color alone.
- Six core watchdog tests and two Windows smoke tests (live hook replacement and
  pause-command parsing).
- GitHub Actions workflow that builds the solution and runs the core tests on
  every push and pull request.
- winget portable manifest and a per-user installer script.
- Issue and pull-request templates, a code of conduct, Dependabot, a README
  banner and this changelog.

### Changed

- Config reload bookkeeping extracted into `ConfigReloadTracker` and covered by
  five unit tests. Behaviour is unchanged.
- `docs/COMPATIBILITY.md` now records real Edge (wide and tall), Discord and
  OpenCode classification results, documents the cold-start UI Automation
  limitation, and adds a keyboard/screen-reader access section.

## 0.6.0 - 2026-11-30

### Changed

- Renamed the project from ScrollShift for Windows to ThumbGlide. Product,
  namespaces, assemblies, solution, executable, named pipe, AppData folders and
  autostart value all moved to the new name.
- Existing `%APPDATA%\ScrollShift\config.conf` is copied to the new folder on
  first run, and a pre-rename autostart value is migrated.
- Upstream ScrollShift attribution and its MIT notice are preserved in
  `NOTICE.md`.

### Added

- `SECURITY.md` and `CONTRIBUTING.md`.
- Public repository and first release.

## 0.5.5 - 2026-11-30

### Added

- Config auto-reload: a `FileSystemWatcher` applies saved edits within about
  half a second, debounces editor save sequences, retries partial writes, and
  keeps the previous settings when an edit is invalid.
- Tray writes suppress the watcher so changing a setting does not reset
  acceleration state.

## 0.5.4 - 2026-11-29

### Added

- `hscroll_keep_titles`, a per-tab keep rule that wins over
  `hscroll_fold_apps` (for example Google Sheets inside Firefox).

## 0.5.3 - 2026-11-29

### Added

- **Thumb wheel priority** tray submenu for *Horizontal when possible*,
  *Vertical always* and *Horizontal only*, persisted without rewriting the rest
  of the config.

## 0.5.2 - 2026-11-29

### Added

- `hscroll_fold_apps` for surfaces Windows cannot classify (Firefox is the
  canonical case).

## 0.5.1 - 2026-11-29

### Fixed

- Chromium tab switches are picked up immediately through a title change
  instead of waiting for the five-second cache refresh.

## 0.5.0 - 2026-11-29

### Changed

- Horizontal input folds only on positive vertical evidence; unknown surfaces
  stay horizontal instead of being hijacked.

### Added

- UI Automation `ScrollPattern` probe with a per-window cache and watchdog.
- `hscroll_probe` and `hscroll_apps` escape hatches.

## 0.4.0 - 2026-11-28

### Added

- `thumbwheel` policy and a HID++ 2.0 bridge that keeps Logitech thumb wheels
  in native reporting, restoring scrolling in apps Options+ ignores.

## 0.3.0 - 2026-11-28

### Added

- `hscroll_profile` per-axis tuning and runtime counters in `--status`.

## 0.2.0 - 2026-11-27

### Added

- `hscroll_fallback` (`off` / `auto` / `always`) and conservative Win32
  scroll-range classification.

## 0.1.1 - 2026-11-26

### Fixed

- Moved `SendInput` to a worker thread, made the hook strictly non-blocking,
  and replaced the mutex with a control channel that only trusts a live answer.

## 0.1.0 - 2026-11-25

### Added

- First prototype: `WH_MOUSE_LL` capture, tagged `SendInput` re-emission, the
  upstream velocity model and four acceleration profiles, tray app and CLI
  diagnostics.
