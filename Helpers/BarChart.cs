using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ScreenTimeTracker.Helpers;

internal sealed record ChartBar(string Axis, string Name, double Hours);

// A small bar chart built from layout cells: it always fits its width, and only
// as many axis labels are written as there is room for.
public sealed class BarChart : Grid
{
    private const double PlotHeight = 104;
    private string _key = "";
    internal event Action<int>? Selected;

    internal void Show(IReadOnlyList<ChartBar> bars, uint color)
    {
        string key = color + "|" + string.Join(";", bars.Select(b => $"{b.Axis},{b.Name},{b.Hours:0.####}"));
        if (key == _key) return;
        _key = key;
        Children.Clear(); RowDefinitions.Clear(); ColumnDefinitions.Clear();
        if (bars.Count == 0) return;

        RowSpacing = 4;
        ColumnSpacing = bars.Count > 60 ? 0 : bars.Count > 31 ? 1 : 3;
        for (int i = 0; i < 2; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in bars) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        double highest = bars.Max(b => b.Hours);
        double ceiling = Ceiling(highest);

        // Gridlines at the top, middle and bottom of the scale.
        var hairline = ChronaPalette.Brush(0x33888888);
        foreach (var (at, label) in new[] { (VerticalAlignment.Top, Duration(ceiling)), (VerticalAlignment.Center, Duration(ceiling / 2)), (VerticalAlignment.Bottom, "") })
        {
            var line = new Border { Height = 1, Background = hairline, VerticalAlignment = at };
            SetColumnSpan(line, bars.Count);
            Children.Add(line);
            var scale = new TextBlock { Text = highest > 0 ? label : "", FontSize = 10, Opacity = .6, VerticalAlignment = at, HorizontalAlignment = HorizontalAlignment.Right };
            SetColumn(scale, bars.Count);
            Children.Add(scale);
        }

        var fill = ChronaPalette.Brush(color);
        for (int i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            // The scale allows a rounding margin, and a negative row height throws.
            double share = highest > 0 ? Math.Clamp(bar.Hours / ceiling, 0, 1) : 0;
            var column = new Grid();
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - share, GridUnitType.Star) });
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(share, GridUnitType.Star) });
            var body = new Border { Background = fill, CornerRadius = new CornerRadius(3, 3, 0, 0), MaxWidth = 22 };
            SetRow(body, 1);
            column.Children.Add(body);

            string description = $"{bar.Name}, {Duration(bar.Hours)}";
            var button = new Button { Content = column, Height = PlotHeight, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                BorderThickness = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            AutomationProperties.SetName(button, description);
            ToolTipService.SetToolTip(button, description);
            int index = i;
            button.Click += (_, _) => Selected?.Invoke(index);
            SetColumn(button, i);
            Children.Add(button);
        }

        int step = bars.Count == 24 ? 6 : (int)Math.Ceiling(bars.Count / 7.0);
        for (int i = 0; i < bars.Count; i += step)
        {
            var label = new TextBlock { Text = bars[i].Axis, FontSize = 11, Opacity = .65, TextTrimming = TextTrimming.CharacterEllipsis };
            SetRow(label, 1); SetColumn(label, i); SetColumnSpan(label, Math.Min(step, bars.Count - i));
            Children.Add(label);
        }
    }

    // The next round number of minutes or hours above the longest bar.
    private static double Ceiling(double hours)
    {
        double minutes = hours * 60;
        foreach (int step in new[] { 1, 2, 4, 10, 20, 30, 60, 120, 240, 360, 480, 720, 960, 1200, 1440 })
            if (minutes <= step + 0.001) return step / 60.0;
        return Math.Ceiling(hours / 24) * 24;
    }

    private static string Duration(double hours) =>
        TimeFormatter.FormatShort(TimeSpan.FromTicks((long)Math.Round(hours * TimeSpan.TicksPerHour)));
}
