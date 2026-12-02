using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;

namespace FloatTodo.WinUI.Views;

internal sealed class TaskTimeFlyout : Flyout
{
    private readonly MemoViewModel _task;
    private readonly double _windowHeight;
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

    internal static void Open(MemoViewModel task, FrameworkElement anchor, Action restore)
    {
        if (!task.HasContent || !anchor.IsLoaded || App.CurrentWindow is not { IsDialogOpen: false } window) return;
        var menu = new MenuFlyout();
        var now = DateTimeOffset.Now;
        var tomorrow = DateTime.SpecifyKind(now.LocalDateTime.Date.AddDays(1).AddHours(9), DateTimeKind.Unspecified);
        while (TimeZoneInfo.Local.IsInvalidTime(tomorrow)) tomorrow = tomorrow.AddMinutes(1);
        var morning = new DateTimeOffset(tomorrow, TimeZoneInfo.Local.GetUtcOffset(tomorrow));
        var custom = false;
        void Item(string key, Action action, string? when = null)
        {
            var item = new MenuFlyoutItem { Text = when is null ? Loc.Get(key) : Loc.Format(key, when) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("QuickTen", () => task.SetCountdown(10, DateTimeOffset.Now), now.AddMinutes(10).ToString("t"));
        Item("QuickMorning", () => task.SetDeadline(morning), morning.ToString("g"));
        Item("CustomTime", () => custom = true);
        if (task.HasTime) Item("TaskClearTime", task.ClearTime);
        window.Main.IsDialogOpen = true;
        menu.Closed += (_, _) =>
        {
            window.Main.IsDialogOpen = false;
            if (custom) anchor.DispatcherQueue.TryEnqueue(() => OpenCustom(task, anchor, restore));
            else restore();
        };
        try { menu.ShowAt(anchor); }
        catch (Exception error)
        {
            window.Main.IsDialogOpen = false;
            window.ViewModel.ErrorMessage = Loc.Get("TaskTimeError") + error.Message;
            restore();
        }
    }

    private static void OpenCustom(MemoViewModel task, FrameworkElement anchor, Action restore)
    {
        if (!task.HasContent || anchor.XamlRoot is not { } root || !anchor.IsLoaded ||
            App.CurrentWindow is not { } window || window.IsDialogOpen) return;
        try
        {
            var flyout = new TaskTimeFlyout(task, root.Size.Height);
            var layout = (FrameworkElement)flyout.Content;
            layout.RequestedTheme = anchor.ActualTheme;
            layout.Width = Math.Min(228, Math.Max(160, root.Size.Width - 52));
            window.Main.IsDialogOpen = true;
            flyout.Closed += (_, _) => { window.Main.IsDialogOpen = false; restore(); };
            flyout.ShowAt(anchor);
        }
        catch (Exception error)
        {
            window.Main.IsDialogOpen = false;
            System.Diagnostics.Trace.TraceWarning(error.ToString());
            window.ViewModel.ErrorMessage = Loc.Get("TaskTimeError") + error.Message;
        }
    }

    private TaskTimeFlyout(MemoViewModel task, double windowHeight)
    {
        _task = task;
        _windowHeight = windowHeight;
        ShowMode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowMode.Standard;
        Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Full;
        FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
        {
            BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"]
        };
        FlyoutPresenterStyle.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(8)));
        FlyoutPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 280d));
        FlyoutPresenterStyle.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, Math.Min(416, windowHeight - 16)));
        FlyoutPresenterStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16)));
        _mode.Items.Add(Loc.Get("TaskCountdown"));
        _mode.Items.Add(Loc.Get("TaskDateTime"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_mode, Loc.Get("TaskTimeMode"));
        _minutes.Header = Loc.Get("TaskMinutes");
        _minutes.Value = task.CountdownMinutes ?? 20;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_minutes, Loc.Get("TaskMinutes"));
        _countdownPanel.Children.Add(_minutes);
        var shortcuts = new Grid { ColumnSpacing = 4 };
        foreach (var minutes in new[] { 10, 20, 30, 60 })
        {
            var button = new Button { Content = Loc.Format("TaskMinuteShortcut", minutes), FontSize = 12, MinWidth = 0 };
            button.Click += (_, _) => _minutes.Value = minutes;
            Grid.SetColumn(button, shortcuts.ColumnDefinitions.Count);
            shortcuts.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(2, 4, 2, 4);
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
        _datePanel.Children.Add(new TextBlock { Text = Loc.Get("TaskDateOnlyHint"), Style = (Style)Application.Current.Resources["SupportingText"], TextWrapping = TextWrapping.Wrap });
        var header = new Grid();
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = Loc.Get("TaskSetTime"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var cancel = new Button { Content = AppIcons.Create(AppIcons.Close, 12), Style = (Style)Application.Current.Resources["IconButtonStyle"] };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cancel, Loc.Get("BtnCancel"));
        ToolTipService.SetToolTip(cancel, Loc.Get("BtnCancel"));
        cancel.Click += (_, _) => Hide();
        Grid.SetColumn(cancel, 1);
        header.Children.Add(cancel);
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(_mode);
        content.Children.Add(_countdownPanel);
        content.Children.Add(_datePanel);
        content.Children.Add(_error);
        content.Children.Add(new TextBlock { Text = Loc.Get("TaskReminderHint"), Style = (Style)Application.Current.Resources["SupportingText"], TextWrapping = TextWrapping.Wrap });
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(_apply);
        _apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        var layout = new Grid { RowSpacing = 8 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(header);
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Grid.SetRow(actions, 2);
        layout.Children.Add(actions);
        Content = layout;
        _mode.SelectionChanged += (_, _) => UpdateMode();
        Opened += (_, _) => ResizePresenter();
        _mode.SelectedIndex = task.HasTime && task.CountdownMinutes is null ? 1 : 0;
        UpdateMode();
        _apply.Click += (_, _) => Apply();
    }

    private void UpdateMode()
    {
        var countdown = _mode.SelectedIndex == 0;
        ResizePresenter();
        _countdownPanel.Visibility = countdown ? Visibility.Visible : Visibility.Collapsed;
        _datePanel.Visibility = countdown ? Visibility.Collapsed : Visibility.Visible;
        _apply.Content = Loc.Get(countdown ? (_task.CountdownMinutes is null ? "TaskStartCountdown" : "TaskRestartCountdown") : "TaskSaveTime");
        _error.IsOpen = false;
        _error.Visibility = Visibility.Collapsed;
    }

    private void ResizePresenter()
    {
        var height = Math.Clamp(_windowHeight - 52, 112, _mode.SelectedIndex == 0 ? 268 : 380);
        var layout = (FrameworkElement)Content;
        layout.MaxHeight = height;
        for (DependencyObject? node = layout; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            if (node is FlyoutPresenter presenter) { presenter.MaxHeight = height + 34; break; }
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
        _error.Visibility = Visibility.Visible;
        _error.IsOpen = true;
    }
}
