# Security policy

## Supported versions

Security fixes land on the latest release. Older builds are not patched.

| Version | Supported |
| --- | --- |
| 0.6.x | yes |
| < 0.6 | no |

## Reporting a vulnerability

Please do **not** open a public issue for a security problem. Use GitHub's
private **Report a vulnerability** flow (the *Security* tab → *Advisories* →
*Report a vulnerability*) so the report stays private until a fix is ready.

Include the version (`ThumbGlide.exe --version`), Windows build, the affected
component, and a minimal reproduction. A proof of concept is welcome, but do not
attach other people's data or credentials.

You can expect an acknowledgement within a few days. This is a volunteer
project, so please allow reasonable time before disclosing publicly.

## Scope

The interesting attack surface is deliberately small, but these parts matter:

- **Global mouse hook (`WH_MOUSE_LL`).** It must never block, must fail open, and
  must pass non-wheel input through untouched.
- **Injection (`SendInput`).** A failure must replay the original event rather
  than swallow it.
- **HID++ thumb-wheel access.** It talks to a local Logitech device over HID; a
  malformed reply must not crash or wedge the tray.
- **Named control pipe (`ThumbGlide.Control.v1`).** It is local-only and accepts
  a fixed command set; a stalled client must not block the app.
- **Config parsing and autostart.** Invalid input must be rejected with a line
  number, and a tray edit must never corrupt unrelated lines.

## What the app does not do

- No network access, telemetry, analytics or update checks.
- No keyboard capture and no pointer capture.
- No elevation by default; it runs as the signed-in user.

## Privacy note

The log at `%LOCALAPPDATA%\ThumbGlide\thumbglide.log` can contain foreground
window titles (for example, the page that was classified) and device model
strings. It stays on the machine and is rotated at 2 MB, but review it before
attaching it to a bug report.

## Unsigned builds

Release executables are not code-signed yet, so Windows SmartScreen may warn.
Build from source if you prefer. A global mouse hook also trips some heuristic
antivirus detections; that is expected behaviour for this class of tool.
