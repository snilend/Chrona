# Advanced Screeny

An independent Windows 11 x64 source fork of [Screeny by Arno Gevorkyan](https://github.com/ArnoGevorkyan/Screeny) under Apache 2.0. This development version has not yet been built or tested on Windows. The upstream Store listing does not install this fork.

## Getting started

Use the [Windows build instructions](docs/development.md). This fork keeps its own profile in `%LOCALAPPDATA%\AdvancedScreeny` and starts with empty history. It runs offline.

Choose **Activity** next to the date picker to compare runtime, foreground time and non-idle time. Select a day, week, month, year or all time, then an application. Select any timeline row to see all three numbers. **Privacy & data** offers local JSON export, automatic retention and deletion.

Read [measurement rules, known limitations and the Windows validation plan](docs/advanced.md) before relying on the results. The background inventory can miss short-lived processes. All new measurements are independent of the original media-aware dashboard.

## Original dashboard

While Screeny runs, it records time for the app you are using.

- Time away appears under **Idle** and does not count toward **Usage Time**, **Daily Average**, the chart, or **Most Used**.
- To see other dates, select the date button. Select a preset such as **Last 7 days**, or select a day in the calendar and then select **Done**.
- The selected dates stay the same at midnight. Select **Today** to see the new day.
- To pause or resume tracking, select the status button that shows **Active** or **Paused**.
- When Screeny detects idle or the screen turns off, it counts time away from your last keyboard or mouse input.
- When you close the window, Screeny keeps running in the notification area. To open the window again, select the Screeny icon. To quit, right-click the icon and select **Exit**.
- If the status shows **Saving delayed**, keep Screeny open so it can try again to save your usage. If it shows **Some usage not saved**, some of your usage is missing from your history.
- If the status shows **History damaged; not saving**, quit Screeny before moving the database and any journal files to a safe place. Restore a working backup or restart without one to start a new history. The [privacy policy](PRIVACY.md#usage-history) lists the file locations.
- To delete your history, right-click the Screeny icon, select **Delete all data…**, and then select **Delete**.

## Privacy

Screeny doesn't upload your usage history. The [privacy policy](PRIVACY.md) explains what Screeny stores and how to remove it.

<a name="building-from-source"></a>
<a name="prerequisites"></a>
<a name="build-steps"></a>

## Contributing

To build and test Screeny, see [Build and test Screeny](docs/development.md).

## License

Screeny is licensed under the [Apache License, Version 2.0](LICENSE.md).
