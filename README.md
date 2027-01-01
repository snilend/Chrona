# Chrona

Chrona shows how long your Windows apps run, how long they stay in the foreground and how much of that time you spend actively using them. Your history stays on your PC.

## Install on Windows 11 x64

Open [Releases](https://github.com/snilend/Chrona/releases) and choose **Chrona-Setup-x64.exe** from the latest preview with an installer. Run the file and follow the setup wizard. The app includes its runtimes. Desktop and sign-in shortcuts are optional. Preview installers are unsigned.

Chrona is an independent fork of [Screeny by Arno Gevorkyan](https://github.com/ArnoGevorkyan/Screeny). See [License](#license) for the terms covering upstream code and new Chrona contributions.

## Explore your activity

Choose **Activity** next to the date picker to compare runtime, foreground time and non-idle time. Select a day, week, month, year or all time, then an application. Select any timeline row to see all three numbers. **Privacy & data** offers local JSON export, automatic retention and deletion.

Read [measurement rules, known limitations and the Windows validation plan](docs/advanced.md) before relying on the results. The background inventory can miss short-lived processes. All new measurements are independent of the original media-aware dashboard.

## Apps and data

**Apps & data** lists each application with its record count and estimated size. You can rename an application, delete its history, or delete a period for every application. History is kept in the `Data` folder beside the app; choose another empty folder and it moves there when Chrona restarts. Uninstalling keeps that folder.

## Updates

**Updates** in the sidebar checks this repository's GitHub releases when you ask. A newer installer is downloaded, compared with the release's `SHA256SUMS.txt` and then run; Chrona reopens afterwards. A release needs both files and a `vX.Y.Z` or `vX.Y.Z-preview.N` tag.

## Original dashboard

While Chrona runs, it records time for the app you are using.

- Time away appears under **Idle** and does not count toward **Usage Time**, **Daily Average**, the chart, or **Most Used**.
- To see other dates, select the date button. Select a preset such as **Last 7 days**, or select a day in the calendar and then select **Done**.
- The selected dates stay the same at midnight. Select **Today** to see the new day.
- To pause or resume tracking, select the status button that shows **Active** or **Paused**.
- When Chrona detects idle or the screen turns off, it counts time away from your last keyboard or mouse input.
- When you close the window, Chrona keeps running in the notification area. To open the window again, select the Chrona icon. To quit, right-click the icon and select **Exit**.
- If the status shows **Saving delayed**, keep Chrona open so it can try again to save your usage. If it shows **Some usage not saved**, some of your usage is missing from your history.
- If the status shows **History damaged; not saving**, quit Chrona before moving the database and any journal files to a safe place. Restore a working backup or restart without one to start a new history. The [privacy policy](PRIVACY.md#usage-history) lists the file locations.
- To delete your history, right-click the Chrona icon, select **Delete all data…**, and then select **Delete**.

## Privacy

Chrona doesn't upload your usage history. The [privacy policy](PRIVACY.md) explains what Chrona stores and how to remove it.

<a name="building-from-source"></a>
<a name="prerequisites"></a>
<a name="build-steps"></a>

## Contributing

To build and test Chrona, see [Build and test Chrona](docs/development.md).

## License

Screeny and all Chrona material previously released under the [Apache License, Version 2.0](LICENSE.md) retain those terms. This includes the code published before the introduction of the personal use license.

The [Chrona Personal Use License](CHRONA-LICENSE.md) applies only to new original contributions owned by snilend from the commit introducing that license onward, unless otherwise specified. It permits personal use of official releases and reserves rights to reuse and redistribute those contributions. Third-party licenses and GitHub viewing and forking rights remain in effect.
