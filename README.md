<p align="center">
  <img src="src/ReArcTile.png" width="96" height="96" alt="ReArc">
</p>

# ReArc Patcher

> [!WARNING]
> **Do not use Arc for everyday browsing.** Arc no longer receives security updates. Updating ReArc does **not** patch Arc or its Chromium engine. Simply opening a page with malicious content can expose you to an unpatched vulnerability, even if you never sign in or download a file. Use a maintained browser for the web.
>
> To study Arc, use an isolated test environment with networking disabled. Choose **Start fresh**, keep personal data and accounts out of it, and leave your everyday shortcuts and Flow Launcher searches unchanged. ReArc does **not** block internet access.

I believe ReArc is most useful as a **working reference for anyone building a successor to Arc**. You can open the original browser, see how Spaces and the sidebar respond as you move between tabs, and compare those interactions with your own implementation.

ReArc is an independent project that requires **Arc for Windows 1.137.1.2 (x64)** to be installed separately. It uses a separate local profile and cannot restore Arc Sync or Arc Max.

**[Download ReArc for Windows](https://github.com/TheGameOnAddict/ReArc/releases/latest/download/ReArc-Patcher.exe)** · [Releases and checksums](https://github.com/TheGameOnAddict/ReArc/releases/latest) · [Changelog](CHANGELOG.md) · [Build from source](#build-from-source)

## 🤖 A note on AI and transparency

ReArc was created entirely using AI, from the source code and interface design to the artwork and documentation. I directed the project, made the design decisions, tested its functionality, and guided its development.

I understand and respect that some people prefer not to use AI-generated software, whether for ethical, security, or personal reasons. If that's a dealbreaker for you, I completely understand.

I've made the source code publicly available so anyone can inspect it, build it themselves, or contribute improvements. Releases are also built publicly through [GitHub Actions](https://github.com/TheGameOnAddict/ReArc/actions/workflows/release.yml).

I believe you deserve to know how the software you use was made, and the decision to use it should always be yours.

## Setup preview

![Security step showing the installed engine, optional version check and required acknowledgment](docs/screenshots/security.png)

**Check versions** optionally asks Google for the Windows Chrome Stable version. It sends no Arc version or profile data. The engine date is the file modification date. Neither the date nor a version match can establish that Arc is safe.

**Remind me when I open Arc** is off by default. When enabled, the [launch reminder](docs/screenshots/reminder.png) appears on shortcut launches. HTTP and HTTPS links, including Flow Launcher searches, skip it.

<details>
<summary>Preview the remaining setup steps</summary>

| First setup | Shortcuts |
| --- | --- |
| [![Import an Arc profile or start fresh](docs/screenshots/profile.png)](docs/screenshots/profile.png) | [![Choose shortcuts and browser icon](docs/screenshots/shortcuts.png)](docs/screenshots/shortcuts.png) |
| **Backups and recovery** | **Final review** |
| [![Settings snapshots, save location and cleanup options](docs/screenshots/backups.png)](docs/screenshots/backups.png) | [![Summary of choices before applying changes](docs/screenshots/review.png)](docs/screenshots/review.png) |

These screenshots use sample data. Select an image to see it at full size.

</details>

## Get started

1. Download **ReArc-Patcher.exe** and close all Arc windows. No administrator access is required.
2. Read the **Security** screen. If you accept the risk, turn on **I understand the risk**, choose a profile below, and enter your start page.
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

## Acknowledgements

Special thanks to the following community projects for their research and efforts to keep Arc alive.

- [**ciankellyy/keep-arc-alive**](https://github.com/ciankellyy/keep-arc-alive) and [**vegetablechicken233/arc-forever**](https://github.com/vegetablechicken233/arc-forever) for documenting Arc's feature flag overrides and shutdown-related flags.
- [**feuerdraws/Arc-Preservation-Patch**](https://github.com/feuerdraws/Arc-Preservation-Patch) for its independent preservation efforts targeting Arc for Windows.

ReArc's launcher, local-session implementation, profile isolation and migration were developed independently. No source code or binaries were copied from these projects.

Thank you to everyone working to preserve a browser so many of us love. 💜

## License

Copyright © 2026 TheGameOnAddict. ReArc Patcher, including [v1.0.0](https://github.com/TheGameOnAddict/ReArc/tree/v1.0.0), is licensed under the [GNU General Public License version 3 only](LICENSE) (`GPL-3.0-only`).

You may use, modify, and share ReArc, including commercially. When distributing modified versions, retain the copyright and license notices, identify your changes, and license the covered work under GPLv3. If you distribute binaries, provide the corresponding source as required by the license.

The license covers ReArc’s original work. Arc itself is distributed separately by its owner.
