# Chrona privacy notice

*Last updated: December 14, 2026*

Chrona keeps your usage history and diagnostic logs on your device. It goes online only when you choose **Check for updates**: it then asks GitHub for this project's releases and, if you confirm, downloads the installer. GitHub sees your IP address and the app name. It doesn't upload your history or logs, send telemetry, or offer cloud sync or backup.

## Usage history

While tracking is on, Chrona checks which app is in the foreground. For each period of use, it saves a record ID, the app's process name and display name, the date, start and end times, duration, whether the app had focus, and when the record was saved.

Chrona also enumerates processes in your Windows session and saves hourly totals by executable name, date, local hour and UTC offset. It uses a batch identifier to prevent duplicate writes. The retention preference is stored in the same SQLite database. It reads executable paths for local identity and icons and reads the age of the last input. It never requests window text, individual keys, typed content or screenshots. Process handles, paths and IDs are transient.

History is stored in `screentime.db` in the `Data` folder beside Chrona. If that location is read-only, as in packaged Windows installs, it is `%LOCALAPPDATA%\Chrona`. **Apps & data** shows the current folder and lets you move history to another one. Custom app names are saved in `app-names.json`, and app icons in `Icons`, in the same folder. SQLite can create journal files alongside the database. History and exports are unencrypted. **Activity → Privacy & data → Export JSON** creates an independent copy of saved visits and hourly measurements in the Exports folder inside the history folder. The first-run marker lives in `%LOCALAPPDATA%\Chrona`. Versions before preview.11 used `%LOCALAPPDATA%\AdvancedScreeny`; Chrona moves its files from there on the first start.

## Diagnostic logs

Chrona writes `app_log.txt` to `%LOCALAPPDATA%\Chrona`. Startup entries can include timestamps, how Chrona started, and Windows and .NET versions. Error entries include the event, the exception type, and an error code. Chrona doesn't let the log grow past 1 MiB.

## Deletion and retention

**Apps & data** deletes the history of one application, or of all applications, for a chosen period. Exports are not changed.

Open **Activity → Privacy & data** to keep 7, 30, 90 or 365 calendar days including today. The default is forever. A confirmed limit deletes older history and applies on subsequent tracking days. Choose **Delete all data…** there or from the in-app actions panel opened by right-clicking the tray icon to clear both history tables after confirmation. A successful reset preserves retention preferences, exports, the first-run marker and diagnostic logs. It does not securely erase storage. Tracking resumes if previously enabled. Remove any exported files separately.

## Windows permissions

The application runs as a full-trust desktop process under your Windows account. Other programs or people with access to your profile may be able to read these files. See the [privacy and dependency review](docs/advanced.md).
