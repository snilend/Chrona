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
    private const double PlotHeight = 110;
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
        for (int i = 0; i < 3; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var _ in bars) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        double highest = bars.Max(b => b.Hours);
        var peak = new TextBlock { FontSize = 11, Opacity = .65, HorizontalAlignment = HorizontalAlignment.Right,
            Text = highest > 0 ? "Peak " + Duration(highest) : "No activity" };
        SetColumnSpan(peak, bars.Count);
        Children.Add(peak);

        var fill = ChronaPalette.Brush(color);
        var empty = ChronaPalette.Brush(0x33888899);
        for (int i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            double share = highest > 0 ? bar.Hours / highest : 0;
            var column = new Grid();
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - share, GridUnitType.Star) });
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(share, GridUnitType.Star) });
            var body = new Border { Background = fill, CornerRadius = new CornerRadius(4), MaxWidth = 34 };
            SetRow(body, 1);
            var stub = new Border { Background = empty, Height = 3, CornerRadius = new CornerRadius(1.5), MaxWidth = 34, VerticalAlignment = VerticalAlignment.Bottom };
            SetRowSpan(stub, 2);
            column.Children.Add(stub);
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
            SetRow(button, 1); SetColumn(button, i);
            Children.Add(button);
        }

        int step = bars.Count == 24 ? 3 : (int)Math.Ceiling(bars.Count / 7.0);
        for (int i = 0; i < bars.Count; i += step)
        {
            var label = new TextBlock { Text = bars[i].Axis, FontSize = 11, Opacity = .65, TextTrimming = TextTrimming.CharacterEllipsis };
            SetRow(label, 2); SetColumn(label, i); SetColumnSpan(label, Math.Min(step, bars.Count - i));
            Children.Add(label);
        }
    }

    private static string Duration(double hours) =>
        TimeFormatter.FormatTimeSpan(TimeSpan.FromTicks((long)Math.Round(hours * TimeSpan.TicksPerHour)));
}
