# ReArc Patcher changelog

## v1.1.0 — 2026-12-24

**Arc remains unmaintained.** This release adds warnings and controls to ReArc Patcher. It does **not** patch Arc or Chromium. Even opening a web page can expose you to an unpatched vulnerability. Use a maintained browser for the web.

### What changed

- The setup wizard opens with a security warning. You must acknowledge the risk before continuing. The final review repeats the warning. Command-line setup is unchanged.
- The wizard displays the installed Chromium version and the age of the engine file when available. The file date does not identify the last security patch.
- **Check versions** contacts Google only when selected. It compares the installed engine with Windows Chrome Stable without sending your Arc version or profile. Matching version numbers cannot establish that Arc is safe.
- **Remind me when I open Arc** adds an optional warning before shortcut launches. It defaults to off. HTTP and HTTPS links, including Flow Launcher searches, skip the reminder.

### Using this release

Download **ReArc-Patcher.exe** and verify it against the attached **SHA256.txt**. The executable is unsigned. Arc for Windows 1.137.1.2 (x64) is required.

For reference work, use an isolated environment with networking disabled and choose **Start fresh**. ReArc does not block network access.

To update an existing runtime, close Arc and choose **Keep my ReArc profile** before applying your settings. **Refresh from Arc** replaces the migrated copy and can erase sign-ins.

## v1.0.0 — 2026-12-23

Initial Windows release with guided profile setup, shortcut and icon options, optional Flow Launcher integration, and settings backup and recovery.
