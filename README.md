<p align="center">
  <img src="src/ReArcTile.png" width="96" height="96" alt="ReArc">
</p>

# ReArc Patcher

Keep using an existing installation of **Arc for Windows 1.137.1.2 (x64)** with a separate local profile. ReArc guides you through importing your Spaces, choosing a start page, and connecting your shortcuts and Flow Launcher searches.

**[Download ReArc for Windows](https://github.com/TheGameOnAddict/ReArc/releases/latest/download/ReArc-Patcher.exe)** · [Releases and checksums](https://github.com/TheGameOnAddict/ReArc/releases/latest) · [Build from source](#build-from-source)

> [!WARNING]
> Arc no longer receives security updates. ReArc cannot restore Arc Sync, Arc Max, or browser security updates. The patcher is an independent project and requires Arc to be installed separately.

## Get started

1. Download **ReArc-Patcher.exe** and close all Arc windows. No administrator access is required.
2. Open the patcher, choose a profile below, and enter your start page.
3. Under **Shortcuts**, choose which links to redirect, whether to use the ReArc icon, and whether to connect Flow Launcher.
4. Under **Backups**, review what will be saved. Check your choices on **Review**, then select **Patch my Arc**.
5. Open Arc from a redirected shortcut or the new **Arc (ReArc)** Start menu entry. The original Windows app listing still opens stock Arc.

| Your goal | Profile choice |
| --- | --- |
| Bring your Spaces, history, bookmarks, and settings over from Arc | **Import from Arc**. Allow enough disk space for a second copy of your profile. |
| Update ReArc or change its icon while keeping your sign-ins | **Keep my ReArc profile**. This option appears when a ReArc profile exists. |
| Try ReArc without importing data | **Start fresh**. This uses a separate profile. |

> [!IMPORTANT]
> Refreshing from Arc replaces your migrated ReArc profile. Changes and sign-ins made since the original import can be lost. Settings backups cannot restore the full profile.

## What changes on your PC

ReArc installs a launcher and stores its profiles under `%LOCALAPPDATA%\ReArc`. The launcher starts the installed Arc package with a local session and disables the farewell screen, forced sign-out, and update prompts. Importing reads your original Arc profile and leaves it in place.

- **Shortcuts** can point to the ReArc launcher. Arc Debug shortcuts retain their debugging port. To change the browser icon later, close Arc, reopen the patcher, keep your profile, and change **Use the ReArc icon**.
- **Flow Launcher** can send web searches to ReArc. The patcher saves a copy of Flow’s settings and prompts you to restart Flow if it is running.

## Backups and recovery

Reopen the patcher and choose **Tools → Backups and recovery**. You can restore Arc settings or Flow Launcher settings, change where future backups go, and delete old snapshots to free space. Existing snapshots stay in their original folder.

Keep shortcut backups if you want to use **Tools → Undo shortcut changes**. Undo restores shortcuts and leaves your ReArc profile intact. Restore Flow Launcher settings separately before removing the runtime.

## Verify a download

The executable is unsigned, so Windows may show a SmartScreen warning. Run this in your download folder and compare the result with **SHA256.txt** from the [same release](https://github.com/TheGameOnAddict/ReArc/releases).

```powershell
Get-FileHash .\ReArc-Patcher.exe -Algorithm SHA256
```

## Build from source

On Windows x64, close any open patcher window and run the following from the repository root.

```powershell
.\build.ps1
```

The script uses the built-in .NET Framework compiler and writes `ReArc Patcher.exe` and `SHA256.txt`. GitHub Actions builds the release download separately from tagged source, so its checksum can differ from the repository copy.

See the [developer handoff](HANDOFF.md) for runtime behavior, command-line switches, and verification notes.

## License

Copyright © 2026 TheGameOnAddict. ReArc Patcher, including [v1.0.0](https://github.com/TheGameOnAddict/ReArc/tree/v1.0.0), is licensed under the [GNU General Public License version 3 only](LICENSE) (`GPL-3.0-only`).

You may use, modify, and share ReArc, including commercially. When distributing modified versions, retain the copyright and license notices, identify your changes, and license the covered work under GPLv3. If you distribute binaries, provide the corresponding source as required by the license.

The license covers ReArc’s original work. Arc itself is distributed separately by its owner.
