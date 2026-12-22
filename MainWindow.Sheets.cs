// Chrona-owned sheets: no flyouts, native popup menus or calendar dialogs.
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ScreenTimeTracker.Helpers;
using Windows.System;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private TaskCompletionSource<bool>? _sheetResult;

    private async Task<bool> ShowSheetAsync(string title, FrameworkElement content, string closeText = "Cancel",
        Button? primary = null, TaskCompletionSource<bool>? result = null, bool scrollContent = true)
    {
        if (_sheetResult != null || _disposed) return false;
        var completion = result ?? new TaskCompletionSource<bool>();
        _sheetResult = completion;
        var previous = FocusManager.GetFocusedElement(DashboardRoot.XamlRoot) as Control;
        var close = new Button { Content = closeText, CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 10, 16, 10) };
        close.Click += (_, _) => completion.TrySetResult(false);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { close } };
        if (primary != null)
        {
            actions.Children.Add(primary);
            primary.Click += (_, _) => completion.TrySetResult(true);
        }
        var surface = new Grid { Padding = new Thickness(22), RowSpacing = 14, CornerRadius = new CornerRadius(14),
            MaxWidth = 520, MaxHeight = Math.Max(200, DashboardRoot.ActualHeight - 48),
            Margin = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = ChronaPalette.Brush(DashboardRoot.ActualTheme == ElementTheme.Dark ? 0xFF2C2C2Eu : 0xFFFFFFFFu),
            TabFocusNavigation = KeyboardNavigationMode.Cycle, KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden };
        surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        surface.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var scroll = new ScrollViewer { Content = content, HorizontalScrollMode = ScrollMode.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        surface.Children.Add(header);
        if (scrollContent) { Grid.SetRow(scroll, 1); surface.Children.Add(scroll); }
        else { scroll.Content = null; Grid.SetRow(content, 1); surface.Children.Add(content); }
        Grid.SetRow(actions, 2); surface.Children.Add(actions);
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) => { e.Handled = true; completion.TrySetResult(false); };
        surface.KeyboardAccelerators.Add(escape);
        AutomationProperties.SetName(surface, title);
        var backdrop = new Border { Background = new SolidColorBrush(Colors.Transparent) };
        backdrop.PointerPressed += (_, e) => { e.Handled = true; completion.TrySetResult(false); };
        SheetLayer.Children.Add(backdrop);
        SheetLayer.Children.Add(surface);
        SheetLayer.Visibility = Visibility.Visible;
        close.Focus(FocusState.Programmatic);
        AnimateEntrance(surface);
        try { return await completion.Task; }
        finally
        {
            SheetLayer.Visibility = Visibility.Collapsed;
            SheetLayer.Children.Clear();
            _sheetResult = null;
            previous?.Focus(FocusState.Programmatic);
        }
    }

    private Button SheetPrimary(string caption) => new() { Content = caption, Background = ChronaPalette.Brush(ChronaPalette.Accent(false)),
        Foreground = new SolidColorBrush(Colors.White), CornerRadius = new CornerRadius(8), Padding = new Thickness(16,10,16,10) };

    // A keyboard-accessible button opening a searchable list inside the Chrona window.
    private sealed class InAppChoice
    {
        private readonly MainWindow _owner;
        private readonly string _label;
        private readonly bool _search;
        private string[] _items = [];
        private int _index = -1;
        internal Button View { get; }
        internal string SelectedLabel => _index < 0 ? _label : _items[_index];
        internal Func<int, UIElement>? CreateSelectedContent { get; set; }
        internal event EventHandler? SelectionChanged;
        internal InAppChoice(MainWindow owner, string label, string[]? items = null, int selected = -1, bool search = false)
        {
            _owner = owner; _label = label; _search = search;
            View = new Button { CornerRadius = new CornerRadius(8), Padding = new Thickness(13,9,13,9),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(View, label);
            View.Click += async (_, _) => await Choose();
            ItemsSource = items ?? [];
            SelectedIndex = selected;
        }
        internal string[] ItemsSource { get => _items; set { _items = value; _index = -1; Refresh(); } }
        internal int SelectedIndex
        {
            get => _index;
            set { int next = value >= 0 && value < _items.Length ? value : -1; if (_index == next) return; _index = next; Refresh(); SelectionChanged?.Invoke(this, EventArgs.Empty); }
        }
        internal bool IsEnabled { get => View.IsEnabled; set => View.IsEnabled = value; }
        private void Refresh()
        {
            var text = new TextBlock { Text = _index < 0 ? _label : _items[_index], TextTrimming = TextTrimming.CharacterEllipsis };
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(CreateSelectedContent?.Invoke(_index) ?? text);
            var arrow = new FontIcon { Glyph = "\uE70D", FontSize = 12 };
            Grid.SetColumn(arrow, 1); grid.Children.Add(arrow);
            View.Content = grid;
            AutomationProperties.SetName(View, _label + (_index >= 0 ? ": " + _items[_index] : ""));
        }
        private async Task Choose()
        {
            var result = new TaskCompletionSource<bool>();
            var list = new StackPanel { Spacing = 5 };
            var panel = new Grid { RowSpacing = 12, Width = Math.Clamp(_owner.DashboardRoot.ActualWidth - 94, 230, 420) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var listScroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, 0, 17, 0) };
            Grid.SetRow(listScroll, 1); panel.Children.Add(listScroll);
            int chosen = -1;
            void Render(string filter)
            {
                list.Children.Clear();
                for (int i = 0; i < _items.Length; i++)
                {
                    if (!_items[i].Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
                    int index = i;
                    var option = new Button { Content = _items[i], HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(12), Padding = new Thickness(12) };
                    if (i == _index) { option.Background = ChronaPalette.Brush(ChronaPalette.Accent(false)); option.Foreground = new SolidColorBrush(Colors.White); }
                    option.Click += (_, _) => { chosen = index; result.TrySetResult(true); };
                    list.Children.Add(option);
                }
                if (list.Children.Count == 0) list.Children.Add(new TextBlock { Text = "No matching applications" });
            }
            if (_search)
            {
                var search = new TextBox { PlaceholderText = "Search applications" };
                search.TextChanged += (_, _) => Render(search.Text);
                panel.Children.Add(search);
            }
            Render("");
            if (await _owner.ShowSheetAsync(_label, panel, result: result, scrollContent: false)) SelectedIndex = chosen;
        }
    }
}
