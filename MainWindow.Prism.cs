using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using ScreenTimeTracker.Services;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private sealed class PrismChart
    {
        public StackPanel View { get; } = new() { Spacing = 8 };

        private const double PlotHeight = 126;
        private static readonly string[] MetricNames = ["Runtime", "Foreground", "Active time"];
        private readonly UISettings _settings = new();
        private readonly AccessibilitySettings _access = new();
        private readonly StackPanel _plot = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
        private readonly TextBlock _range = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _title = new() { Text = "Activity over time", FontSize = 17 };
        private PrismPoint[] _points = [];
        private long _scale;
        private readonly List<Storyboard> _animations = [];

        public PrismChart()
        {
            View.Children.Add(_title);
            View.Children.Add(_legend);
            View.Children.Add(_range);
            View.Children.Add(new ScrollViewer
            {
                Content = _plot,
                HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            View.ActualThemeChanged += (_, _) => Render(animate: false, []);
            View.Unloaded += (_, _) => StopAnimations();
        }

        public void SetPoints(PrismPoint[] points)
        {
            var previous = _points;
            var oldScale = _scale;
            _points = points;
            _scale = Math.Max(1L, points.Select(p => Math.Max(p.Runtime, Math.Max(p.Foreground, p.Active)))
                .DefaultIfEmpty().Max());
            Render(animate: true, previous, oldScale);
        }

        private void StopAnimations()
        {
            foreach (var animation in _animations)
                animation.Stop();
            _animations.Clear();
        }

        private void Render(bool animate, PrismPoint[] previous, long oldScale = 1)
        {
            StopAnimations();
            _plot.Children.Clear();
            _legend.Children.Clear();
            var highContrast = _access.HighContrast;
            var palette = View.ActualTheme == ElementTheme.Dark
                ? new uint[] { 0xA69AFF, 0xFF76BA, 0xFFAA65 }
                : new uint[] { 0x5734CE, 0xC40D74, 0xA9430D };
            Brush Paint(int i) => highContrast
                ? new SolidColorBrush(_settings.UIElementColor(UIElementType.WindowText))
                : PrismBrush(palette[i]);
            double[] widths = [9, 7, 5];
            const string empty = "No activity to chart.";
            _range.Text = _points.Length == 0 ? empty :
                $"Scale: 0 to {ElapsedLabel(_scale)}. Active time excludes idle time.";
            if (_points.Length == 0) return;
            for (int i = 0; i < MetricNames.Length; i++)
            {
                _legend.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 5, Children =
                    {
                        new Border { Width = widths[i], Height = 9, Background = Paint(i),
                            CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = MetricNames[i], FontSize = 12 }
                    }
                });
            }

            var motion = View.IsLoaded && animate && _settings.AnimationsEnabled && !highContrast && _points.Length <= 31;
            var storyboard = new Storyboard();
            var prior = previous.ToDictionary(p => p.Label, StringComparer.Ordinal);
            foreach (var point in _points)
            {
                long[] values = [point.Runtime, point.Foreground, point.Active];
                string description = $"{point.Label}: runtime {ElapsedLabel(point.Runtime)}, " +
                    $"foreground {ElapsedLabel(point.Foreground)}, active {ElapsedLabel(point.Active)}";
                var triple = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 2,
                    Height = PlotHeight, HorizontalAlignment = HorizontalAlignment.Center
                };
                for (int i = 0; i < values.Length; i++)
                {
                    // A fixed plot area keeps the columns aligned and lets the compositor animate their fills.
                    var transform = new ScaleTransform { ScaleY = (double)values[i] / _scale };
                    var bar = new Border
                    {
                        Width = widths[i], Height = PlotHeight, Background = Paint(i),
                        CornerRadius = new CornerRadius(3, 3, 0, 0),
                        RenderTransform = transform, RenderTransformOrigin = new Windows.Foundation.Point(.5, 1)
                    };
                    triple.Children.Add(bar);
                    if (motion)
                    {
                        var old = prior.GetValueOrDefault(point.Label);
                        long previousValue = old is null ? 0 : i switch
                            { 0 => old.Runtime, 1 => old.Foreground, _ => old.Active };
                        var animation = new DoubleAnimation
                        {
                            From = (double)previousValue / Math.Max(1, oldScale),
                            To = transform.ScaleY,
                            Duration = new Duration(TimeSpan.FromMilliseconds(240)),
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                            FillBehavior = FillBehavior.Stop
                        };
                        Storyboard.SetTarget(animation, transform);
                        Storyboard.SetTargetProperty(animation, nameof(ScaleTransform.ScaleY));
                        storyboard.Children.Add(animation);
                    }
                }
                var group = new StackPanel { Width = 48, Spacing = 4, Children =
                {
                    triple,
                    new TextBlock { Text = point.Label, FontSize = 10, TextAlignment = TextAlignment.Center,
                        MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis }
                }};
                ToolTipService.SetToolTip(group, description);
                AutomationProperties.SetName(group, description);
                _plot.Children.Add(group);
            }
            if (storyboard.Children.Count == 0) return;
            try
            {
                storyboard.Begin();
                _animations.Add(storyboard);
            }
            catch (Exception ex)
            {
                App.LogException("Activity animation could not start", ex);
            }
        }
    }

    private static SolidColorBrush PrismBrush(uint rgb) => new(Windows.UI.Color.FromArgb(
        255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private static Border PrismCard(UIElement child) => new()
    {
        Child = child, Padding = new Thickness(14), CornerRadius = new CornerRadius(14),
        BorderThickness = new Thickness(1)
    };

    private static void ColorPrismCards(FrameworkElement scope, Border hero, TextBlock caption,
        TextBlock value, Border plot, Border ranking)
    {
        var highContrast = new AccessibilitySettings().HighContrast;
        var ui = new UISettings();
        var dark = scope.ActualTheme == ElementTheme.Dark;
        var text = highContrast
            ? new SolidColorBrush(ui.UIElementColor(UIElementType.WindowText))
            : new SolidColorBrush(Colors.White);
        var stroke = highContrast
            ? text
            : PrismBrush(dark ? 0x594978u : 0xDED4F2u);
        if (highContrast)
            hero.Background = new SolidColorBrush(ui.UIElementColor(UIElementType.Window));
        else
            hero.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops = {
                    new GradientStop { Offset = 0, Color = PrismBrush(0x38207Bu).Color },
                    new GradientStop { Offset = 1, Color = PrismBrush(0x721A84u).Color }
                }
            };
        caption.Foreground = value.Foreground = text;
        hero.BorderBrush = plot.BorderBrush = ranking.BorderBrush = stroke;
        plot.Background = ranking.Background = highContrast ? hero.Background : PrismBrush(dark ? 0x251A39u : 0xF9F4FFu);
    }
}
