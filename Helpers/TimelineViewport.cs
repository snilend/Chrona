using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ScreenTimeTracker.Helpers;

// Zoom controls change only the visible chart viewport, never the underlying data.
internal sealed class TimelineViewport
{
    private readonly CartesianChart _chart;
    private readonly Slider _pan = new() { Minimum = 0, Maximum = 1, StepFrequency = 1, IsEnabled = false, MinWidth = 42 };
    private readonly Button _out = new() { Content = "−", CornerRadius = new CornerRadius(10), Padding = new Thickness(9,3,9,3) };
    private readonly Button _in = new() { Content = "+", CornerRadius = new CornerRadius(10), Padding = new Thickness(9,3,9,3) };
    private readonly Button _fit = new() { Content = "Fit", CornerRadius = new CornerRadius(10), Padding = new Thickness(9,3,9,3) };
    private readonly TextBlock _span = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private int _count, _visible, _start;
    private bool _updating;
    internal Grid View { get; } = new() { ColumnSpacing = 5 };

    internal TimelineViewport(CartesianChart chart, string id)
    {
        _chart = chart;
        AutomationProperties.SetName(_out, "Zoom out timeline");
        AutomationProperties.SetName(_in, "Zoom in timeline");
        AutomationProperties.SetName(_fit, "Fit entire day");
        AutomationProperties.SetName(_pan, "Scroll timeline");
        AutomationProperties.SetAutomationId(_span, id + "Span");
        AutomationProperties.SetAutomationId(_in, id + "ZoomIn");
        AutomationProperties.SetAutomationId(_out, id + "ZoomOut");
        AutomationProperties.SetAutomationId(_fit, id + "Fit");
        for (int i = 0; i < 5; i++) View.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        FrameworkElement[] controls = [_pan, _out, _span, _in, _fit];
        for (int i = 0; i < controls.Length; i++) { Grid.SetColumn(controls[i], i); View.Children.Add(controls[i]); }
        _out.Click += (_, _) => Zoom(false);
        _in.Click += (_, _) => Zoom(true);
        _fit.Click += (_, _) => { _visible = _count; _start = 0; Apply(); };
        _pan.ValueChanged += (_, e) => { if (!_updating) { _start = (int)Math.Round(e.NewValue); Apply(); } };
        chart.SizeChanged += (_, _) => Apply();
        chart.PointerWheelChanged += (_, e) =>
        {
            if (_count == 0 || !e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) return;
            int delta = e.GetCurrentPoint(chart).Properties.MouseWheelDelta;
            if (delta != 0) { Zoom(delta > 0); e.Handled = true; }
        };
    }

    internal void Configure(bool hourly)
    {
        int count = hourly ? _chart.XAxes?.FirstOrDefault()?.Labels?.Count ?? 0 : 0;
        bool wasFull = _visible == _count;
        _count = count;
        if (wasFull || _visible == 0) _visible = count;
        View.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Apply();
    }

    private void Zoom(bool inward)
    {
        if (_count == 0) return;
        int center = _start + _visible / 2;
        _visible = inward ? Math.Max(3, (_visible + 1) / 2) : Math.Min(_count, _visible * 2);
        _start = center - _visible / 2;
        Apply();
    }

    private void Apply()
    {
        if (_count == 0 || _chart.XAxes?.FirstOrDefault() is not Axis axis) return;
        _visible = Math.Clamp(_visible, Math.Min(3, _count), _count);
        _start = Math.Clamp(_start, 0, _count - _visible);
        axis.MinLimit = _start - .5;
        axis.MaxLimit = _start + _visible - .5;
        int availableLabels = Math.Max(2, (int)((_chart.ActualWidth - 48) / 55));
        axis.MinStep = Math.Max(1, (int)Math.Ceiling((double)_visible / availableLabels));
        axis.ForceStepToMin = true;
        _updating = true;
        _pan.Maximum = Math.Max(1, _count - _visible);
        _pan.Value = _start;
        _pan.IsEnabled = _visible < _count;
        _in.IsEnabled = _visible > 3;
        _out.IsEnabled = _fit.IsEnabled = _visible < _count;
        _span.Text = $"{_visible}h";
        _updating = false;
    }
}
