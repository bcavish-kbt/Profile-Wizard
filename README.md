# Profile Wizard

A portable Windows utility by Brennen Cavish / The Killer Bee's for administrator-directed profile backups, selected-folder transfers, and removal of inactive local profiles.

## Status

Experimental. Current builds are unsigned. Test restoration on disposable machines before relying on it for real migrations. Windows 10/11 with .NET Framework 4.8 are the initial targets. Windows 7 compatibility is untested.

## Features

- Select multiple local or domain profiles for snapshot-based capture, including signed-in source users.
- Capture full profiles or selected folders with optional compression and verified ZIP packaging.
- Keep a local backup while optionally delivering captured files to a user-selected SMB share.
- Inspect, verify, and restore complete packages into existing destination profiles with the same SID.
- Review inactive local profiles for deletion, with tech/admin exclusions and custom name patterns.
- Launch separately obtained Glary Utilities and WizTree copies. They are optional external tools and are not included in the public release.
- Save Entra migration preparation settings and view the current PC's join-state report.

Actual Entra profile conversion, domain joining, cross-account SID mapping, password-encrypted backups, and application installation migration are not implemented. Backups are not encrypted or authenticated; hashes detect accidental damage. Chrome credentials and machine-bound secrets are not guaranteed portable. A successful capture does not prove application compatibility after restore.

## Build and run

On Windows, from PowerShell 7:

```powershell
./build.ps1 -OutputDirectory 'dist/app-only' -NoImage -AppOnly
./tests/run.ps1
./tests/ui-smoke.ps1
./tests/app-only-release.ps1 -Directory 'dist/app-only'
```

No .NET SDK or NuGet download is needed: the build uses the installed .NET Framework compiler. The EXE requests administrator rights. Keep ProfileWizard.exe.config beside ProfileWizard.exe. The app-only release does not require vendor binaries to build or run. The default internal build mode may expect locally supplied vendor tools; always use -AppOnly for public artifacts.

Choose a destination folder, select users and a capture mode, and create a backup. In Restore, choose the ZIP/folder to inspect it automatically. Destination users must already have profiles with the same SID and be signed out. Folder-only packages support Merge; full-profile Replace retains the previous profile folder for manual recovery. Deletion requires explicit confirmation and affects local cached profiles, not AD accounts. Escape requests cancellation at the next safe stopping point.

## Uninstall and retained data

There is no installer or background service. Close the app and remove its program folder. Optional theme/tool path settings remain in the Windows user's LocalAppData/Profile Wizard folder; session logs remain in TEMP/ProfileWizard-logs. Migration preparation settings may remain beside the EXE. Backups, network-delivered files, and profile recovery folders are intentionally retained until the administrator removes them. Restored files or deleted profiles are not automatically rolled back by uninstalling the program.

## Code signing policy

See [CODE-SIGNING.md](CODE-SIGNING.md). Free signing has not been approved or configured. No signed publisher or SmartScreen reputation is claimed.

## Privacy and third-party tools

See [PRIVACY.md](PRIVACY.md) and [THIRD-PARTY.md](THIRD-PARTY.md). This program will not transfer information to other networked systems unless specifically requested by its operator. Logs and backups can contain sensitive profile paths, account identifiers, and file data.

## License

MIT — copyright 2026 The Killer Bee's. See [LICENSE](LICENSE). Third-party utilities retain their own licenses and are obtained separately.
