# ReArc Patcher

**ReArc Patcher** is a guided Windows setup for keeping an installed **Arc for Windows 1.137.1.2** usable after the December 22, 2026 sunset. It copies your Arc data into a separate ReArc profile, installs a small ReArc runtime, redirects your existing Arc shortcut(s) to it, and can route **Flow Launcher** web searches through it.

It needs no administrator rights. It does not modify the installed Arc package or your original Arc profile data under `Local\Arc`.

## Quick start

1. Download **[ReArc-Patcher.exe](https://github.com/TheGameOnAddict/ReArc/releases/latest/download/ReArc-Patcher.exe)** from the [latest release](https://github.com/TheGameOnAddict/ReArc/releases/latest). Verify it with the **SHA256.txt** attached to that release. The executable is unsigned.
2. Close every Arc window and double-click **ReArc-Patcher.exe**.
3. Choose your profile and start page, then select **Next**. Keep an existing ReArc profile to preserve sign-ins. **Refresh replaces the migrated copy.** First-time defaults include the following options.
   - copy your current Arc Spaces, history, bookmarks and settings;
   - start at `https://www.google.com/`;
   - take over existing Arc shortcuts;
   - add **Arc (ReArc)** to the Start Menu;
   - connect Flow Launcher web searches to ReArc when Flow Launcher is installed;
   - back up Arc's small settings files.
4. Select **Review**, check your choices, then click **Patch my Arc**. The first copy can take a minute or two for a large profile. Leave the window open until it says **ReArc is ready**.
5. Close ReArc Patcher. Launch Arc using the same taskbar/desktop/Start Menu shortcut you used before, or use the new **Arc (ReArc)** Start Menu entry.

The resulting ReArc window should open at Google. Use Ctrl+O, the address bar, or drag-and-drop to open local HTML files from inside Arc.

> **Important:** Arc's built-in entry in the Windows app list is registered by the MSIX package. ReArc cannot safely replace that entry without replacing/re-signing Arc. It stays the stock farewell version. Use a retargeted `.lnk` shortcut (taskbar pin, desktop shortcut, Start Menu shortcut) or the new **Arc (ReArc)** entry.

## The options

| Option | What it does |
| --- | --- |
| **Copy my Arc data** / **Refresh my ReArc copy** | Copies the old `Local\Arc` directory into `%LOCALAPPDATA%\ReArc\Profile`. The original is only read. |
| **Keep my existing ReArc profile** | Reuses the profile already in `%LOCALAPPDATA%\ReArc`; changes you made while browsing with ReArc are kept. |
| **Start with a clean ReArc profile** | Switches to `Profile-Clean` with a tiny fresh profile instead of your old data. |
| **Start page** | The page ReArc opens in a new window. Default: `https://www.google.com/`. Must be `http://` or `https://`. |
| **Block shutdown sign-out, farewell banner and automatic updates** | Always applied. Pins `arc-force-sign-out-enabled=false`, `arc-farewell-banner-enabled=false`, `arc-updates-dialog-enabled=false`, and `auto-updates-enabled=false`. |
| **Take over my existing Arc shortcuts** | Finds user-level `.lnk` shortcuts for Arc (taskbar pins, desktop, Start Menu), saves a copy, and points them at the ReArc runtime. |
| **Use the ReArc icon** | On by default. Requests the ringed A for ReArc browser windows and sets it on managed shortcuts. Turn it off to use Arc’s icon. |
| **Add Arc (ReArc) to the Start Menu** | Creates a clearly named Start Menu shortcut in `%APPDATA%\Microsoft\Windows\Start Menu\Programs`. |
| **Connect Flow Launcher web searches to ReArc** | Shows when Flow Launcher's `Settings.json` is present. Sets Flow's Arc custom browser to the ReArc runtime and selects it for web searches. If Flow is open, the patcher asks to restart it: it closes Flow, writes the setting, and reopens Flow. |
| **Back up Arc's small settings files** | Saves `company.thebrowser.arc.plist` and the `Storable*.json` files under `Arc-settings-<time>`. This is not a copy of the full browser profile. Use the **Backups...** window to restore or delete snapshots and to change where future backups go. |

## What gets installed

Everything ReArc installs is under:

`%LOCALAPPDATA%\ReArc`

| Item | Meaning |
| --- | --- |
| `ReArc Runtime.exe` | The hidden launcher used by your shortcuts; the same program as ReArc Patcher, with `--run` |
| `state.ini` | Selected profile, start page, cached Arc executable and version, and browser icon preference |
| `Profile\` | Your copied Arc data plus the synthetic local session |
| `Profile-Clean\` | A fresh profile, if you chose the clean option |
| `Backups\` | Default backup root: shortcut backups, Flow Launcher settings backups and small Arc-settings snapshots. The root can be changed in **Backups...**. |
| `shortcut-changes.tsv` | Manifest used by **Undo shortcut changes** |
| `seeds\StorableAuthState.json` | Synthetic local session used when a profile has no session |
| `config.ini` | Stores the chosen future backup location |
| `patcher.log` | Log of command-line patch/undo operations |

The installed Arc package under `C:\Program Files\WindowsApps` and the original Arc data under
`%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_ttt1ap7aakyb4\LocalCache\Local\Arc` are never edited by ReArc Patcher.

Arc also has a shared UserDefaults file at `%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_ttt1ap7aakyb4\LocalCache\Local\company.thebrowser.arc.plist`, outside the `Local\Arc` profile folder. Any running Arc process may update that file, so ReArc includes it in the small settings backup rather than assuming it is immutable.

## Why shortcuts are retargeted

To change the icon later, close Arc, select **Keep my ReArc profile**, set **Use the ReArc icon** under **Shortcuts**, then review and patch again. ReArc updates shortcuts it already manages even if you skip adding other shortcuts. The patcher keeps its own icon.

Arc Debug shortcuts keep their configured debugging port when redirected. If an older build dropped that port, ReArc can recover it from the original shortcut backup. If Windows already reports a missing item on a pin, unpin it and pin the working Start menu shortcut again.

With the switch on, the runtime stays open for the lifetime of the Arc process it starts to apply the icon to new windows. Windows may cache pinned icons or use Arc’s packaged identity. Running browser grouping and icon changes still need live verification.

On this Arc build the farewell takeover is driven by the remote/local `arc-force-sign-out-enabled` flag. A stock launch has no ReArc switches. Attempts to persist the override in Arc's own preferences did not survive its startup path, and a direct copy of the package outside the MSIX identity fails at `Windows.ApplicationModel.AppLifecycle.AppInstance` (`0x80040154`). Replacing the signed MSIX would require creating and trusting a new package certificate and could break Arc.

The safe equivalent is to keep the installed package and redirect the user-level Arc `.lnk` shortcuts to the ReArc runtime:

1. ReArc Runtime starts the installed `Arc.exe` with hidden-to-the-user switches:
   - `--user-data-dir="<ReArc profile>\User Data"`
   - `-customApplicationDataBaseURLPath "<ReArc profile>"`
   - `-transientFeatureFlagOverrides "arc-force-sign-out-enabled=false|..."`
   - `--onboarding-skip-wizard --onboarding-force-complete`
   - `--new-window "https://www.google.com/"`
2. Before launch, the copied profile has a small local `StorableAuthState.json` user (`Time Vault`) so the closed-signup/sign-in gate is skipped. This is a synthetic local display identity, not a real Arc account.
3. The original shortcut is copied to `Backups\Shortcuts-<time>` and can be restored by **Undo shortcut changes**.

## Flow Launcher

If Flow Launcher has been configured to use Arc as its web-search browser, it normally opens a custom browser path or falls back to the Windows browser association. The Windows association goes to the stock MSIX Arc and shows the farewell screen, so ReArc updates Flow Launcher's own setting instead:

- `%APPDATA%\FlowLauncher\Settings\Settings.json` is backed up under `%LOCALAPPDATA%\ReArc\Backups\FlowLauncher-<time>`.
- The `CustomBrowserList` entry named **Arc** has its `Path` changed to `%LOCALAPPDATA%\ReArc\ReArc Runtime.exe`.
- `CustomBrowserIndex` is set to that entry, so Flow Launcher's Web Search results use ReArc.
- Flow Launcher only reads this file at startup. When Flow is running, the patcher asks to restart it, closes Flow before writing the file, then reopens Flow after applying it.
- When Flow submits a search, it starts the runtime with the search URL as the argument. ReArc Runtime handles that URL directly, and if an Arc window is already open it hands the URL to the same ReArc instance so the search opens as a new tab in the existing window rather than opening stock Arc.

You can verify it by opening Flow Launcher, typing `cheese`, and pressing Enter. It should open the Google search in ReArc, whether or not Arc was already running.

## Backups, recovery and cleanup

Click **Backups...** in ReArc Patcher to open **ReArc Backups and Recovery**.

- **Where backups go:** the default is `%LOCALAPPDATA%\ReArc\Backups`. Use **Browse...**, then **Save location**, to send future backups to a folder of your choice. Existing snapshots stay where they are; they are not moved. **Use default** switches future backups back to the default folder.
- **What a backup is:** the Arc-settings snapshots contain `Storable*.json` and `company.thebrowser.arc.plist` (about 6.2 MB in this profile). Flow Launcher snapshots contain its `Settings.json` (about 25 KB). Shortcut backups contain the original `.lnk` copies (a few KB). These are **not** copies of the roughly 2 GB ReArc profile. Deleting these snapshots will not free the large profile copy.
- **Restore Flow Launcher:** select a `FlowLauncher-*` snapshot and click **Restore selected**. The patcher closes Flow Launcher if it is running, copies that snapshot back to `%APPDATA%\FlowLauncher\Settings\Settings.json`, and restarts Flow Launcher.
- **Restore Arc settings:** select an `Arc-settings-*` snapshot and click **Restore selected**. With Arc closed, it copies the saved `Storable*.json` and Arc preferences plist back to the original Arc data locations. This does not change the ReArc profile.
- **Restore shortcuts:** select the `Shortcuts-*` snapshot in the list only to inspect it. Shortcut restoration is done by **Undo shortcut changes** on the main window, which uses the backup mapping.
- **Delete backups:** select one or more snapshot rows (Ctrl/Shift-click), click **Delete selected**, and confirm. Deletion is permanent. If a selected row is a shortcut backup, the confirmation warns that this can make Undo unavailable. You can delete the Arc-settings and Flow Launcher snapshots independently while keeping the shortcut backups.

To reclaim the large copy, the files to remove are `%LOCALAPPDATA%\ReArc\Profile` (the migrated working copy) or the original Arc data, not these snapshot folders. Delete them only after you no longer need the fallback; the patcher does not automatically delete the 2 GB profile.

## Startup delay

The original ReArc runtime called PowerShell's `Get-AppxPackage` to find Arc on every launch. `state.ini` now caches the validated `arcExe` and `arcVersion` at patch time, so the runtime goes straight to `Arc.exe`.

Measured here from starting the runtime to a visible Arc window:

- before the cache: about **1.74–1.75 s**
- with the cache: about **1.23–1.43 s**

That removes roughly half a second on this machine. What remains is the .NET runtime startup plus Arc's own startup. The runtime wrapper is still required so existing shortcuts and Flow Launcher pass the isolation/offline switches and search URLs.

## Google CAPTCHA in Flow Launcher

An occasional Google CAPTCHA is Google's server-side bot check, not an Arc sign-in/farewell screen and not evidence that ReArc changed your account. It can appear because Flow's search URL is opened as a fresh navigation in a copied profile. If it appears, complete it normally; if it becomes frequent, choose a different Flow Web Search source (for example DuckDuckGo) or open Google directly inside ReArc. ReArc does not try to bypass CAPTCHA.

## Undo and clean-up

- **Undo shortcut changes** restores every shortcut ReArc retargeted and removes shortcuts ReArc created. The copied ReArc profile is deliberately kept.
- Flow Launcher's browser setting is not rolled back by the shortcut-only Undo button; a copy of the original settings is kept under `%LOCALAPPDATA%\ReArc\Backups\FlowLauncher-<time>`.
- **Uninstall manually:** click Undo, then delete `%LOCALAPPDATA%\ReArc`. The stock Arc package and original Arc data are still where they were.
- **Reset ReArc data:** close Arc, delete `%LOCALAPPDATA%\ReArc\Profile`, then run ReArc Patcher again with **Copy my Arc data**.
- **Update ReArc:** run a newer ReArc Patcher, keep the existing ReArc profile, and click Patch. The runtime is replaced; the profile is kept.

## Verified here

The guided build was checked by opening and closing the first screen only. On 2026-12-23 the earlier build was exercised end to end against Arc for Windows 1.137.1.2:

- GUI detection: `Arc for Windows 1.137.1.2 found`.
- Full copy from the old Arc profile: 16,000+ files / about 2 GB; the selected copies retained 14 Spaces and 66 sidebar items.
- Existing pinned Arc shortcut was backed up and retargeted; launching it produced an Arc window at Google. An independent DevTools check of the ReArc runtime showed page targets `Google` at `https://www.google.com/`.
- The final pinned-shortcut launch showed both isolation switches (`--user-data-dir=...\ReArc\Profile\User Data` and `-customApplicationDataBaseURLPath ...\ReArc\Profile`) and wrote zero files into the original `Local\Arc` profile directory during that launch.
- **Undo** restored the original pinned shortcut target and arguments and removed the **Arc (ReArc)** Start Menu shortcut.
- Reapplying after Undo retargeted the pinned shortcut again.
- Flow Launcher Settings.json now has its Arc browser entry pointing to `%LOCALAPPDATA%\ReArc\ReArc Runtime.exe`, with Arc selected. Its older 2.1.3 build has no `--query` CLI switch, so the final Enter-in-Flow UI step must be clicked manually. The exact URL path Flow uses was tested through the runtime: with ReArc already open, calling `ReArc Patcher.exe "https://www.google.com/search?q=cheese"` produced the `cheese - Google Search` page in the existing single Arc process.
- **Backups...** was exercised through the GUI: it listed the snapshot folders and sizes, changed the future backup location to a custom folder, switched back to the default, deleted one selected snapshot, and restored the most recent Flow Launcher snapshot (which stopped and restarted Flow Launcher and kept its Arc browser path on ReArc).
- `state.ini` after the final patch contains the validated `arcExe` and `arcVersion` cache, and repeated launches through the cached path still open Arc.
- The original Arc `Local\Arc` profile files and the installed Arc package were left in place; the shared Arc preferences plist is included in the small settings backup.

Not verified: every possible Arc extension, login-backed feature, theme, or other third-party profile. Account sync, Arc Max, update checks, and other former vendor services are not restored. Google still needs internet access. This is an offline-preservation harness, not a security update or a full binary recompile.

## Build from source

The GUI is plain .NET Framework WinForms (built into Windows 10/11) and needs no SDK:

```powershell
.\build.ps1
```

`build.ps1` invokes `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` and embeds [ReArc.ico](src/ReArc.ico). It writes `ReArc Patcher.exe` and updates `SHA256.txt`. Source: [src\ReArcPatcher.cs](src/ReArcPatcher.cs), per-monitor DPI/long-path manifest: [src\app.manifest](src\app.manifest).

Windows SmartScreen may warn about the unsigned executable. The repository’s [SHA256.txt](SHA256.txt) covers only the local build in this folder. GitHub Actions builds releases separately on Windows from tagged source and publishes a matching checksum with each release.

## Command line (for tests and scripting)

```text
ReArc Patcher.exe --apply --mode=copy --url=https://www.google.com/ --take-shortcuts --start-menu --backup
ReArc Patcher.exe --apply --mode=keep --url=https://www.google.com/ --take-shortcuts --start-menu --backup
ReArc Patcher.exe --apply --mode=clean --url=https://www.google.com/ --take-shortcuts --start-menu --backup
ReArc Patcher.exe --apply --mode=keep --url=https://www.google.com/ --take-shortcuts --start-menu --backup --flow-launcher
ReArc Patcher.exe --undo
```

The same operations append a line to `%LOCALAPPDATA%\ReArc\patcher.log`.
