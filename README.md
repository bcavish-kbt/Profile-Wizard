# Profile Wizard

A portable Windows utility by Brennen Cavish / Killer Bee Technology for moving user profiles from one PC to another, plus a few handy PC tools. Nothing to install.

Current version: **1.0**. Download it from [Releases](https://github.com/bcavish-kbt/Profile-Wizard/releases).

## Status

Experimental. Current builds are unsigned. Test restores on spare machines before relying on it for real migrations. Targets Windows 10/11 with .NET Framework 4.8.

## Features

- **Backup:** pick one or more local or domain profiles (signed-in users included, via snapshots). Saves a compressed backup to a folder, USB drive or network share. Optional password encryption. Optional machine items: installed-program list, printers, drivers and Wi-Fi.
- **Skips what doesn't need copying:** caches and temp files; launcher games (Steam, Epic, EA, Ubisoft, Battle.net, GOG, Riot, Rockstar, Amazon, itch.io) over 2 GB. Smaller games are kept.
- **Restore:** a guided restore onto the same or a different account, with permission repair, shortcut and taskbar-pin fixes, and a printable "What to do next" page for each restored user. Apps that didn't install can be tried again later with Recovery > **Retry failed apps**.
- **Remove Profiles:** review inactive local profiles for deletion, with admin exclusions and name patterns. Finds and fixes broken (TEMP) profiles.
- **Tools page** (Chris Titus WinUtil is included; Glary, WizTree and Revo aren't, see "Adding the tools" below):
  - create a local account;
  - a read-only BitLocker check (drive status, and whether the recovery key was backed up to Entra ID or AD);
  - **Reliability Monitor** (`perfmon /rel`);
  - Chris Titus WinUtil (included), and launchers for separately obtained Glary Utilities, WizTree and Revo Uninstaller.
- **Printers:** add network printers by port, with an INF driver wizard.
- **Name / Domain:** rename the PC, join or leave a domain, run a Group Policy update.
- **Entra:** work in progress. Saves preparation settings and shows the PC's join state. Restoring a backup into an Entra account on a PC that is already joined is a preview; it has not been tested on an Entra-joined PC yet.
- **Settings:** themes (with Reset to default colors), start-up checks that are all off until you turn them on, and a **Check for updates** button.

Not implemented: full Entra profile conversion. Desktop apps are reinstalled from installers saved in the backup or through WinGet where possible; some still have to be installed by hand. Chrome passwords and other machine-bound secrets may not carry over. A successful backup does not prove an application will work after restore.

## Adding the tools and printer drivers

The release ZIP has `Tools\Glary`, `Tools\WizTree`, `Tools\Revo`, `Tools\WinUtil` and `printer-library` folders. `Tools\WinUtil` holds Chris Titus Tech's WinUtil script (`winutil.ps1`, MIT, unchanged, with its license). The other folders are empty apart from a **HOW TO ADD.txt**, because those tools' and drivers' licenses don't allow sharing them.

| Tool | Get it from | Put it in |
|---|---|---|
| Glary Utilities | [glarysoft.com/downloads](https://www.glarysoft.com/downloads/), **Free Portable** ZIP | extract into `Tools\Glary` |
| WizTree | [diskanalyzer.com/download](https://diskanalyzer.com/download), **Download Portable** | extract into `Tools\WizTree` (free for personal use only) |
| Revo Uninstaller | [revouninstaller.com](https://www.revouninstaller.com/products/revo-uninstaller-free/), **Download Free Portable** | the ZIP itself, unopened, in `Tools\Revo` |
| Chris Titus WinUtil | included: Chris Titus Tech's `winutil.ps1` | **Run WinUtil** runs it, or opens [GitHub](https://github.com/ChrisTitusTech/winutil/releases/latest) for his newest version |
| Printer drivers | the printer maker's site | Printers → **Open printer library** → **Add packages…** |

If a tool is missing, its button in the app shows the same steps and can open the download page and the folder.

## Build and test

On Windows, from PowerShell:

```powershell
./build.ps1 -OutputDirectory 'dist/app-only' -NoImage -AppOnly -Engine zip
./tests/run.ps1
./tests/ui-smoke.ps1
./tests/app-only-release.ps1 -Directory 'dist/app-only'
```

No .NET SDK or NuGet download is needed: the build uses the .NET Framework compiler that ships with Windows. The EXE asks for administrator rights. The public app-only build uses ZIP compression and contains no third-party binaries. Internal builds use the Zstd engine and bundle vendor tools from local folders that are not in this repository. More test suites live in `tests/` (one `.ps1` per suite).

## Uninstall and retained data

There is no installer or background service. Close the app and delete its folder. Theme and tool-path settings stay in `%LOCALAPPDATA%\Profile Wizard`; so does the list for Retry failed apps, until everything on it is installed. Session logs stay in `%TEMP%\ProfileWizard-logs`. Backups, delivered files and profile recovery folders are kept until an administrator removes them. Uninstalling does not roll back restores or profile deletions.

## Code signing policy

See [CODE-SIGNING.md](CODE-SIGNING.md). Free signing has not been approved or configured. No signed publisher or SmartScreen reputation is claimed.

## Privacy and third-party tools

See [PRIVACY.md](PRIVACY.md) and [THIRD-PARTY.md](THIRD-PARTY.md). This program does not send information to other networked systems unless its operator asks it to. Logs and backups can contain sensitive profile paths, account identifiers and file data.

## License

MIT, copyright 2026 Killer Bee Technology. See [LICENSE](LICENSE). Third-party utilities keep their own licenses and are obtained separately.
