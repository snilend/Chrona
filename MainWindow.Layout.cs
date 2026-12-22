// Wide windows use two columns; narrow ones stack them.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private const double TwoColumnWidth = 820;
    private const double PageWidth = 1280;

    private static void Arrange(Grid host, FrameworkElement left, FrameworkElement right, double width)
    {
        bool wide = width >= TwoColumnWidth;
        host.ColumnSpacing = wide ? 14 : 0;
        host.ColumnDefinitions[0].Width = new GridLength(wide ? 2 : 1, GridUnitType.Star);
        host.ColumnDefinitions[1].Width = new GridLength(wide ? 3 : 0, GridUnitType.Star);
        Grid.SetColumn(right, wide ? 1 : 0);
        Grid.SetRow(right, wide ? 0 : 1);
    }

    private static Grid TwoColumns(FrameworkElement left, FrameworkElement right)
    {
        var host = new Grid { RowSpacing = 14 };
        host.ColumnDefinitions.Add(new ColumnDefinition());
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(right, 1);
        host.Children.Add(left);
        host.Children.Add(right);
        host.SizeChanged += (_, e) => Arrange(host, left, right, e.NewSize.Width);
        return host;
    }

    private void CardLayout_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Arrange(CardLayout, LeftColumn, RightColumn, e.NewSize.Width);

    // The app's icon, or a glyph while there is none. Idle time has its own.
    private Grid AppIconElement(string process, double size)
    {
        var record = new Models.AppUsageRecord { ProcessName = process };
        var host = new Grid { Width = size, Height = size, CornerRadius = new CornerRadius(size / 3.5),
            Background = Helpers.ChronaPalette.Brush(0x557761DC), VerticalAlignment = VerticalAlignment.Center };
        var placeholder = new FontIcon { Glyph = record.PlaceholderGlyph, FontSize = size * .45 };
        var image = new Image { Width = size * .7, Height = size * .7 };
        host.Children.Add(placeholder);
        host.Children.Add(image);
        if (!record.IsIdle) _ = ResolveIdentityIconAsync(LiveRecord(process) ?? record, image, placeholder);
        return host;
    }

    // A record from the dashboard carries the window and process the icon came from.
    private Models.AppUsageRecord? LiveRecord(string process) =>
        _designReport.ListedApps.Where(a => string.Equals(a.ProcessName, process, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Record).FirstOrDefault();
}
