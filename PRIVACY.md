# Privacy

Profile Wizard has no built-in telemetry, advertising, analytics, maintainer upload, or automatic cloud backup.

The operator selects source profiles and a local backup destination. Optional network delivery sends data only to the share specified by the operator. Backup manifests and logs include account identifiers, profile paths, filenames, hashes, and operation results. Backups can include personal documents, browser data, and application settings. Operators control storage, access, transfer, retention, and deletion of those files.

Settings > Updates > Check for updates contacts GitHub (api.github.com) only when the button is clicked. It asks for the newest version number and sends nothing about the PC or its users. As with any website, GitHub sees the network's IP address. Nothing is downloaded or installed.

Restores that reinstall apps use Windows' WinGet, which downloads from its own catalog and from the app makers.

Theme and external tool-path preferences are saved under the current user's LocalAppData/Profile Wizard folder. If apps or Windows features could not be installed, their names are kept there too (failed-apps.json) for Retry failed apps; the file is deleted once everything on it is installed. The "What to do next" page on a restored user's desktop can name that user's network drives and default printer. Logs are written to TEMP/ProfileWizard-logs. Entra preparation settings are saved beside the EXE and contain proposed account names and a sign-in domain, not passwords. The read-only device inspection command can log device and tenant identifiers.

The application does not collect or store authentication passwords or configure automatic sign-in. The sign-in suggestion option changes the suggested username after restore; Windows policy may override it.

Launching an external utility starts a separate application, which has its own features, license, and privacy policy. See THIRD-PARTY.md. Profile Wizard does not control or silently start cleanup operations in that utility.

There is no automatic deletion of backups or session logs on exit. Remove them according to your organization's retention requirements.
