using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;

namespace FloatTodo.WinUI.Views;

internal sealed class TaskTimeFlyout : Flyout
{
    private readonly MemoViewModel _task;
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumberBox _minutes = new()
    {
        Minimum = 1, Maximum = 525600, SmallChange = 1,
        SpinButtonPlacementMode = Microsoft.UI.Xaml.Controls.NumberBoxSpinButtonPlacementMode.Compact
    };
    private readonly CalendarDatePicker _date = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleSwitch _includeTime = new();
    private readonly TimePicker _time = new() { ClockIdentifier = "24HourClock", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _countdownPanel = new() { Spacing = 10 };
    private readonly StackPanel _datePanel = new() { Spacing = 10 };
    private readonly InfoBar _error = new() { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
    private readonly Button _apply = new() { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };

    public TaskTimeFlyout(MemoViewModel task)
    {
        _task = task;
        ShowMode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowMode.Standard;
        Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Full;
        FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter));
        FlyoutPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 280d));
        FlyoutPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 452d));
        _mode.Items.Add(Loc.Get("TaskCountdown"));
        _mode.Items.Add(Loc.Get("TaskDateTime"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_mode, Loc.Get("TaskTimeMode"));
        _minutes.Header = Loc.Get("TaskMinutes");
        _minutes.Value = task.CountdownMinutes ?? 20;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_minutes, Loc.Get("TaskMinutes"));
        _countdownPanel.Children.Add(_minutes);
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var minutes in new[] { 10, 20, 30, 60 })
        {
            var button = new Button { Content = Loc.Format("TaskMinuteShortcut", minutes), Padding = new(6, 4, 6, 4), FontSize = 12, MinWidth = 0 };
            button.Click += (_, _) => _minutes.Value = minutes;
            shortcuts.Children.Add(button);
        }
        _countdownPanel.Children.Add(shortcuts);
        _date.Header = Loc.Get("TaskDueDate");
        var local = task.DueAt?.ToLocalTime() ?? DateTimeOffset.Now;
        var selectedDate = task.DueDate?.ToDateTime(TimeOnly.MinValue) ?? local.Date;
        _date.Date = new DateTimeOffset(selectedDate, TimeZoneInfo.Local.GetUtcOffset(selectedDate));
        _includeTime.Header = Loc.Get("TaskSpecifyTime");
        _includeTime.IsOn = task.DueAt is not null && task.CountdownMinutes is null;
        _time.Header = Loc.Get("TaskDueTime");
        _time.Time = new TimeSpan(local.Hour, local.Minute, 0);
        _time.Visibility = _includeTime.IsOn ? Visibility.Visible : Visibility.Collapsed;
        _includeTime.Toggled += (_, _) => _time.Visibility = _includeTime.IsOn ? Visibility.Visible : Visibility.Collapsed;
        _datePanel.Children.Add(_date);
        _datePanel.Children.Add(_includeTime);
        _datePanel.Children.Add(_time);
        _datePanel.Children.Add(new TextBlock { Text = Loc.Get("TaskDateOnlyHint"), TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var content = new StackPanel { Spacing = 14, Width = 230 };
        content.Children.Add(new TextBlock { Text = Loc.Get("TaskSetTime"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(_mode);
        content.Children.Add(_countdownPanel);
        content.Children.Add(_datePanel);
        content.Children.Add(_error);
        content.Children.Add(new TextBlock { Text = Loc.Get("TaskReminderHint"), TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(_apply);
        _apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (task.HasTime)
        {
            var clear = new Button { Content = Loc.Get("TaskClearTime"), HorizontalAlignment = HorizontalAlignment.Stretch };
            clear.Click += (_, _) => { task.ClearTime(); Hide(); };
            actions.Children.Add(clear);
        }
        content.Children.Add(actions);
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420 };
        _mode.SelectionChanged += (_, _) => UpdateMode();
        _mode.SelectedIndex = task.HasTime && task.CountdownMinutes is null ? 1 : 0;
        UpdateMode();
        _apply.Click += (_, _) => Apply();
    }

    private void UpdateMode()
    {
        var countdown = _mode.SelectedIndex == 0;
        _countdownPanel.Visibility = countdown ? Visibility.Visible : Visibility.Collapsed;
        _datePanel.Visibility = countdown ? Visibility.Collapsed : Visibility.Visible;
        _apply.Content = Loc.Get(countdown ? (_task.CountdownMinutes is null ? "TaskStartCountdown" : "TaskRestartCountdown") : "TaskSaveTime");
        _error.IsOpen = false;
    }

    private void Apply()
    {
        if (_mode.SelectedIndex == 0)
        {
            // Commit a typed value before reading it, including keyboard activation.
            _minutes.Focus(FocusState.Programmatic);
            _mode.Focus(FocusState.Programmatic);
            var minutes = _minutes.Value;
            if (!double.IsFinite(minutes) || minutes < 1 || minutes > 525600 || minutes != Math.Truncate(minutes))
            {
                Fail(Loc.Get("TaskMinutesInvalid"));
                return;
            }
            _task.SetCountdown((int)minutes, DateTimeOffset.UtcNow);
            Hide();
            return;
        }
        if (_date.Date is not { } selected)
        {
            Fail(Loc.Get("TaskDateRequired"));
            return;
        }
        var date = DateOnly.FromDateTime(selected.DateTime);
        if (!_includeTime.IsOn) { _task.SetDate(date); Hide(); return; }
        var local = date.ToDateTime(TimeOnly.FromTimeSpan(_time.Time), DateTimeKind.Unspecified);
        if (TimeZoneInfo.Local.IsInvalidTime(local))
        {
            Fail(Loc.Get("TaskTimeInvalid"));
            return;
        }
        _task.SetDeadline(new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local)));
        Hide();
    }

    private void Fail(string message)
    {
        _error.Message = message;
        _error.IsOpen = true;
    }
}
