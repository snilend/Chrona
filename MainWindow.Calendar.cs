using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ScreenTimeTracker.Helpers;
using System.Globalization;

namespace ScreenTimeTracker;

public sealed partial class MainWindow
{
    private bool _calendarOpen;

    // A Chrona calendar composed of ordinary in-app controls. The same calendar
    // handles historical overview selection and the activity explorer's anchor.
    private async Task<(DateTime Start, DateTime? End)?> ChooseChronaDateAsync(DateTime initial, DateTime? initialEnd, bool allowRange)
    {
        if (_calendarOpen) return null;
        _calendarOpen = true;
        try
        {
            DateTime month = new(initial.Year, initial.Month, 1);
            DateTime start = initial.Date;
            DateTime? end = initialEnd?.Date;
            bool waitingForEnd = false;
            var monthLabel = new TextBlock { FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var previous = new Button { Content = "‹", FontSize = 22, CornerRadius = new CornerRadius(12), MinWidth = 44 };
            var next = new Button { Content = "›", FontSize = 22, CornerRadius = new CornerRadius(12), MinWidth = 44 };
            AutomationProperties.SetName(previous, "Previous month");
            AutomationProperties.SetName(next, "Next month");
            var calendar = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
            for (int i = 0; i < 7; i++)
            {
                calendar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                calendar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            var range = new ToggleSwitch { Header = "Date range", IsOn = allowRange && initialEnd.HasValue, Visibility = allowRange ? Visibility.Visible : Visibility.Collapsed };
            var selected = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
            var today = new Button { Content = "Today", CornerRadius = new CornerRadius(12) };
            var header = new Grid { ColumnSpacing = 8 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(monthLabel, 1);
            Grid.SetColumn(next, 2);
            header.Children.Add(previous); header.Children.Add(monthLabel); header.Children.Add(next);
            monthLabel.HorizontalAlignment = HorizontalAlignment.Center;
            var dialog = new ContentDialog
            {
                Title = "Select dates", XamlRoot = DashboardRoot.XamlRoot,
                PrimaryButtonText = "Show activity", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                Content = new StackPanel { Spacing = 14, MinWidth = 310, Children = { header, calendar, range, selected, today } }
            };

            void Render()
            {
                monthLabel.Text = month.ToString("MMMM yyyy");
                previous.IsEnabled = month > new DateTime(1900, 1, 1);
                next.IsEnabled = month.AddMonths(1) <= DateTime.Today;
                selected.Text = waitingForEnd ? "Choose the final day" : DatePickerPopup.FormatPeriod(start, end);
                dialog.IsPrimaryButtonEnabled = !waitingForEnd;
                calendar.Children.Clear();
                for (int i = 0; i < 7; i++)
                {
                    var dayName = new TextBlock { Text = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames[(i + 1) % 7],
                        FontSize = 11, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center };
                    Grid.SetColumn(dayName, i); calendar.Children.Add(dayName);
                }
                int offset = ((int)month.DayOfWeek + 6) % 7;
                int days = DateTime.DaysInMonth(month.Year, month.Month);
                for (int d = 1; d <= days; d++)
                {
                    var date = month.AddDays(d - 1);
                    int cell = offset + d - 1;
                    var button = new Button { Content = d.ToString(CultureInfo.CurrentCulture), CornerRadius = new CornerRadius(12),
                        HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 39, MinWidth = 0, Padding = new Thickness(0), IsEnabled = date <= DateTime.Today };
                    AutomationProperties.SetName(button, date.ToString("D"));
                    bool endpoint = date == start || date == end;
                    if (endpoint || (end.HasValue && date > start && date < end.Value))
                    {
                        button.Background = ChronaPalette.Brush(endpoint ? 0xFF7460EB : 0xFF57519D);
                        button.Foreground = new SolidColorBrush(Colors.White);
                    }
                    button.Click += (_, _) =>
                    {
                        if (!range.IsOn) { start = date; end = null; waitingForEnd = false; }
                        else if (!waitingForEnd) { start = date; end = null; waitingForEnd = true; }
                        else { end = date >= start ? date : start; start = date < start ? date : start; waitingForEnd = false; }
                        Render();
                    };
                    Grid.SetRow(button, cell / 7 + 1); Grid.SetColumn(button, cell % 7);
                    calendar.Children.Add(button);
                }
            }
            previous.Click += (_, _) => { month = month.AddMonths(-1); Render(); };
            next.Click += (_, _) => { month = month.AddMonths(1); Render(); };
            today.Click += (_, _) => { start = DateTime.Today; end = null; waitingForEnd = false; month = new DateTime(start.Year, start.Month, 1); Render(); };
            range.Toggled += (_, _) => { end = null; waitingForEnd = range.IsOn; Render(); };
            Render();
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? (start, end == start ? null : end) : null;
        }
        finally { _calendarOpen = false; }
    }
}
