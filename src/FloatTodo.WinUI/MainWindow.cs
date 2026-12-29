using FloatTodo.Core.Models;
using FloatTodo.Core.Services;
using FloatTodo.ViewModels;
using FloatTodo.WinUI.Services;
using FloatTodo.WinUI.Windowing;
using FloatTodo.WinUI.Interop;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;

namespace FloatTodo.WinUI;

public sealed partial class MainWindow : Window
{
#if DEBUG
    // Allow the isolated development instance to be discovered by native UI
    // test tools. Production floating windows stay out of the task switcher.
    private static readonly bool UiTest = Environment.GetCommandLineArgs().Contains("--ui-test") && Environment.GetCommandLineArgs().Contains("--data-dir");
#else
    private static readonly bool UiTest = false;
#endif
    public PanelSurface PanelRoot { get; } = new();
    public Grid DragHandle { get; } = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsTabStop = true };
    public Grid SettingsDragHandle { get; } = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsTabStop = true };
    public Grid CurrentDragHandle => _isSettingsActive ? SettingsDragHandle : DragHandle;
    private readonly Grid _host = new();
    private readonly SystemBackdropElement _material = new() { CornerRadius = new(10), IsHitTestVisible = false };
    private readonly Border _solid = new() { CornerRadius = new(10), IsHitTestVisible = false };
    private ToggleButton? _pin;
    private Button? _overflowButton;
    private Button? _settingsButton;
    private Button? _addButton, _previewButton;
    private FrameworkElement? _viewSelector;
    private Action? _updateHeaderLayout;
    private readonly bool _isFirstRun;
    private Button? _updateButton;
    private bool _exitPending;
    private TextBlock? _updateFlyoutDesc;
    private readonly Grid _normalHeader;
    private readonly Grid _settingsHeader;
    private readonly MainPage _normalPage;
    private readonly Views.SettingsPage _settingsPage;
    private readonly DesktopPreviewView _previewView;
    private PreviewInputController? _previewInput;
    private long _modeRevision;
    public bool IsPreviewMode { get; private set; }
    private bool _isSettingsActive;
    private bool _previewFromSettings;
    private BackdropType? _materialKind;
    public MainViewModel Main { get; }
    public TodayViewModel ViewModel => Main.Today;
    public AppSettings Settings => Main.Settings;
    public bool IsDialogOpen => Main.IsDialogOpen;
    private readonly MemoSaveCoordinator _save;
    private readonly TaskReminderCoordinator _reminders;
    private readonly StorageService _settingsStore;
    private Shell.TrayIconService? _tray;
    private Shell.GlobalHotKeyService? _hotkey;
    private DockController? _dock;
    private bool _closing;

    public void ShowPanel() { ExitPreview(); _dock?.Show(true); }
    public void HidePanel() { if (IsPreviewMode) ExitPreview(); else _dock?.Hide(true); }
    public void SaveSettings() => _settingsStore.SaveSettingsDebounced(Settings);

    public bool ShouldBeTopmost => IsPreviewMode || Main.Topmost;

    private static bool IsTopmost(nint hwnd) => (NativeMethods.GetWindowLongPtr(hwnd, -20).ToInt64() & 8) != 0;

    public void ApplyTopmost(bool showWithoutActivation = false)
    {
        if (showWithoutActivation) AppWindow.Show(false);
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (hwnd == 0) return;
        var expected = ShouldBeTopmost;
        if (IsTopmost(hwnd) == expected) { UpdatePinVisual(); return; }
        const uint keepGeometryAndFocus = 0x0001 | 0x0002 | 0x0010;
        // HWND_NOTOPMOST puts us ahead of every ordinary window. When repairing
        // an inactive panel, demote it directly behind the user's foreground app.
        if (!expected)
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != 0 && foreground != hwnd && !IsTopmost(foreground) &&
                NativeMethods.GetWindowThreadProcessId(foreground, out var pid) != 0 && pid != Environment.ProcessId &&
                NativeMethods.SetWindowPos(hwnd, foreground, 0, 0, 0, 0, keepGeometryAndFocus) && !IsTopmost(hwnd))
            {
                UpdatePinVisual();
                return;
            }
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.IsAlwaysOnTop != expected)
            presenter.IsAlwaysOnTop = expected;
        if (IsTopmost(hwnd) == expected) { UpdatePinVisual(); return; }
        if (!NativeMethods.SetWindowPos(hwnd, expected ? -1 : -2, 0, 0, 0, 0, keepGeometryAndFocus))
        {
            var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            System.Diagnostics.Trace.TraceWarning($"FloatTodo topmost={expected}, actual={IsTopmost(hwnd)}, Win32={error}");
            ViewModel.ErrorMessage = Loc.Format("WindowOrderError", error);
        }
        UpdatePinVisual();
    }

    private async Task EnterPreviewAsync(bool fromSettings = false)
    {
        if (IsPreviewMode || IsDialogOpen) return;
        StopFeatureGuide();
        _previewFromSettings = fromSettings;
        ViewModel.FinishEditingExcept();
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(PanelRoot.XamlRoot)) popup.IsOpen = false;
        var revision = ++_modeRevision;
        IsPreviewMode = true;
        PanelRoot.IsHitTestVisible = false;
        _dock?.SuspendForPreview();
        ApplyTopmost();
        try
        {
            SetPreviewLayout(true);
            _previewInput ??= new(this, ShowPanel);
            _previewInput.Enable();
            await FadeHostAsync((float)Math.Clamp(Settings.Appearance.PreviewOpacity, .4, 1), 140);
        }
        catch (Exception e)
        {
            if (revision != _modeRevision) return;
            ExitPreview();
            ViewModel.ErrorMessage = Loc.Get("PreviewError") + e.Message;
        }
    }

    private void ExitPreview()
    {
        if (!IsPreviewMode) return;
        ++_modeRevision;
        _previewInput?.Disable(); // Restore input before changing the visible page.
        IsPreviewMode = false;
        SetPreviewLayout(false);
        ApplyTopmost();
        _dock?.ResumeFromPreview();
        _ = FadeHostAsync(1, 160);
        ConfigureInputRegions();
    }

    private void SetPreviewLayout(bool preview)
    {
        _previewView.SetActive(preview);
        if (preview)
        {
            _normalHeader.Visibility = Visibility.Collapsed;
            _normalPage.Visibility = Visibility.Collapsed;
            _settingsHeader.Visibility = Visibility.Collapsed;
            _settingsPage.Visibility = Visibility.Collapsed;
            _previewView.Visibility = Visibility.Visible;
        }
        else
        {
            _previewView.Visibility = Visibility.Collapsed;
            if (_previewFromSettings)
            {
                _settingsHeader.Visibility = Visibility.Visible;
                _settingsPage.Visibility = Visibility.Visible;
                _normalHeader.Visibility = Visibility.Collapsed;
                _normalPage.Visibility = Visibility.Collapsed;
                _settingsPage.RefreshFromSettings();
            }
            else
            {
                _normalHeader.Visibility = Visibility.Visible;
                _normalPage.Visibility = Visibility.Visible;
                _settingsHeader.Visibility = Visibility.Collapsed;
                _settingsPage.Visibility = Visibility.Collapsed;
            }
            _previewFromSettings = false;
        }
        // The host owns preview opacity; applying it here too squares the setting.
        _previewView.Opacity = 1;
        PanelRoot.IsHitTestVisible = !preview;
        PanelRoot.BorderThickness = new(preview ? 0 : 1);
        ApplyMaterial();
    }

    private Task FadeHostAsync(float opacity, int milliseconds)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_host);
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = opacity;
            _host.Opacity = opacity;
            return Task.CompletedTask;
        }
        var revision = _modeRevision;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batch = visual.Compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
        animation.InsertExpressionKeyFrame(0, "this.StartingValue"); animation.InsertKeyFrame(1, opacity);
        batch.Completed += (_, _) =>
        {
            if (revision == _modeRevision) { visual.Opacity = opacity; _host.Opacity = opacity; }
            animation.Dispose();
            batch.Dispose();
            done.TrySetResult();
        };
        visual.StartAnimation("Opacity", animation); batch.End();
        return done.Task;
    }

    public MainWindow(TodayViewModel viewModel, MemoService memos, string? settingsPath)
    {
        Title = Loc.Get("WindowTitle");
        // Set before the first Activate/Show, not only after the content has loaded.
        try { if (AppWindow.IsShownInSwitchers != UiTest) AppWindow.IsShownInSwitchers = UiTest; } catch { }
        var appIcoPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (System.IO.File.Exists(appIcoPath))
        {
            AppWindow.SetIcon(appIcoPath);
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            // Native resize borders reserve an invisible 8px inset, defeating flush docking.
            presenter.IsResizable = false;
        }
        _settingsStore = new(settingsPath);
        _isFirstRun = !_settingsStore.HasSettings;
        Main = new(viewModel, _settingsStore.LoadSettings());
        Main.SettingsChanged += SaveSettings;
        Main.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(MainViewModel.Topmost):
                    ApplyTopmost();
                    break;
                case nameof(MainViewModel.Theme):
                case nameof(MainViewModel.Backdrop):
                case nameof(MainViewModel.PreviewOpacity):
                    ApplyAppearance();
                    break;
                case nameof(MainViewModel.IsDialogOpen):
                    if (!Main.IsDialogOpen && _pendingReminder is { } pending)
                    {
                        _pendingReminder = null;
                        DispatcherQueue.TryEnqueue(() => HandleReminder(pending, "open", 0));
                    }
                    _dock?.UpdatePollState();
                    break;
                case nameof(MainViewModel.AutoHide):
                case nameof(MainViewModel.IsSettingsOpen):
                    _dock?.UpdatePollState();
                    break;
            }
        };
        _solid.Style = (Style)Application.Current.Resources["SolidPanelFill"];
        PanelRoot.Style = (Style)Application.Current.Resources["PanelSurface"];
        PanelRoot.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Grid.SetRowSpan(_material, 2); Grid.SetRowSpan(_solid, 2);
        PanelRoot.Children.Add(_solid); PanelRoot.Children.Add(_material);
        PanelRoot.RowDefinitions.Add(new() { Height = GridLength.Auto });
        PanelRoot.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _normalHeader = CreateHeader(); PanelRoot.Children.Add(_normalHeader);
        _settingsHeader = CreateSettingsHeader(); PanelRoot.Children.Add(_settingsHeader);
        var page = _normalPage = new MainPage { DataContext = viewModel };
        Grid.SetRow(page, 1);
        PanelRoot.Children.Add(page);
        _settingsPage = new Views.SettingsPage();
        Grid.SetRow(_settingsPage, 1);
        _settingsPage.Visibility = Visibility.Collapsed;
        _settingsPage.Initialize(Main);
        _settingsPage.PeekPreviewRequested += async () => await EnterPreviewAsync(fromSettings: true);
        _settingsPage.FeatureGuideRequested += () =>
        {
            ShowPanel();
            NavigateToMain();
            StartFeatureGuide(replay: true);
        };
        PanelRoot.Children.Add(_settingsPage);
        _previewView = new DesktopPreviewView { DataContext = viewModel, Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(_previewView, 2); PanelRoot.Children.Add(_previewView);
        _host.Children.Add(PanelRoot);
        _host.SizeChanged += (_, e) =>
        {
            if (_host.Clip is RectangleGeometry rg)
                rg.Rect = new(0, 0, e.NewSize.Width, e.NewSize.Height);
            else
                _host.Clip = new RectangleGeometry { Rect = new(0, 0, e.NewSize.Width, e.NewSize.Height) };
        };
        Content = _host;
        PanelRoot.Tapped += OutsideCardTapped;
        var addShortcut = new KeyboardAccelerator { Key = Windows.System.VirtualKey.N, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        addShortcut.Invoked += (_, args) =>
        {
            if (_isSettingsActive || IsPreviewMode || IsDialogOpen || _exitPending || _normalPage.IsComposing) return;
            ViewModel.NewMemoCommand.Execute(null);
            args.Handled = true;
        };
        PanelRoot.KeyboardAccelerators.Add(addShortcut);
        AttachListShortcuts();
        PanelRoot.SizeChanged += (_, _) =>
        {
            if (_dock?.IsInteracting != true)
            {
                ConfigureInputRegions();
            }
        };
        AppWindow.Changed += (_, change) =>
        {
            if (IsPreviewMode && (change.DidSizeChange || change.DidPositionChange)) _previewInput?.Position();
            if (change.DidPresenterChange || change.DidZOrderChange)
                DispatcherQueue.TryEnqueue(() => { if (!_closing) ApplyTopmost(); });
        };
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Settings.Window.Width, (int)Settings.Window.Height));
        ApplyTopmost();
        SystemBackdrop = new TransparentWindowBackdrop(WinRT.Interop.WindowNative.GetWindowHandle(this));
        ConfigureToolWindow();
        ApplyAppearance();
        MemoPath = memos.FilePath;
        _save = new(memos, viewModel, DispatcherQueue);
        ViewModel.EditorSubmitted += ReturnAfterCapture;
        ViewModel.ContinuedEditing += (previous, next) => { if (_captureMemo == previous) _captureMemo = next; };
        _reminders = new(viewModel, DispatcherQueue, task =>
        {
            LastReminder = (task.Id, task.ReminderToken!.Value);
            _normalPage.SetReminderActions(true);
            if (App.Notifications?.TryShow(task.Id, task.Text, LastReminder.Value.Token) != true)
                _tray?.ShowReminder(Loc.Get("TaskReminderTitle"), task.Text);
            ViewModel.ReminderMessage = Loc.Format("TaskReminderMessage", task.Text);
        });
        ViewModel.ScheduleRefreshRequested += () =>
        {
            if (LastReminder is { } last && ViewModel.Memos.FirstOrDefault(m => m.Id == last.Id)?.MatchesReminder(last.Token) != true)
            {
                LastReminder = null;
                ViewModel.ReminderMessage = "";
            }
        };
        PanelRoot.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape && IsPreviewMode) { ShowPanel(); e.Handled = true; return; }
            if (e.Key == Windows.System.VirtualKey.Escape && _isSettingsActive && !IsPreviewMode)
            {
                NavigateToMain();
                e.Handled = true;
            }
        };
        UpdateService.StatusChanged += UpdateStatusChanged;
        Activated += async (_, e) =>
        {
            if (_exitPending || _closing) return;
            ConfigureToolWindow();
            ApplyTopmost();
            if (!IsPreviewMode && e.WindowActivationState == WindowActivationState.Deactivated) { if (!Main.IsDialogOpen && !_isSettingsActive) { _returnWindow = 0; ViewModel.FinishEditingExcept(); } await _save.FlushAsync(); }
        };
        AppWindow.Closing += (_, args) =>
        {
            if (_closing) return;
            args.Cancel = true;
            DispatcherQueue.TryEnqueue(RequestExit);
        };
        PanelRoot.Loaded += (_, _) => InitializeShell();
        Closed += (_, _) =>
        {
            UpdateService.StatusChanged -= UpdateStatusChanged;
            _settingsPage.Disconnect();
            _modeRevision++;
            _previewInput?.Dispose(); _tray?.Dispose(); _hotkey?.Dispose(); _dock?.Dispose();
            _material.SystemBackdrop = null; SystemBackdrop = null;
            _settingsStore.Dispose();
        };
    }

    internal void RequestExit() => _ = ExitAsync(restart: false);
    internal void RequestUpdateRestart() => _ = ExitAsync(restart: true);
    internal Task<bool> RetrySaveAsync() => _save.FlushAsync();

    private async Task ExitAsync(bool restart)
    {
        if (_exitPending || _closing) return;
        _exitPending = true;
        _normalPage.IsEnabled = _settingsPage.IsEnabled = false;
        _host.IsHitTestVisible = false;
        try
        {
            if (!await _save.FlushAsync())
            {
                ShowPanel();
                NavigateToMain();
                return;
            }
            if (restart || (Main.InstallOnExit && UpdateService.ReadyInstallerPath is not null))
            {
                if (!await UpdateService.TryStartInstallerAsync(restart) && restart)
                {
                    ViewModel.ErrorMessage = Loc.Get("UpdateVerificationFailed");
                    NavigateToMain();
                    return;
                }
            }
            _closing = true;
            StopFeatureGuide();
            _reminders.Dispose();
            UpdateService.CancelAll();
            _settingsStore.SaveSettingsImmediately(Settings);
            Close();
        }
        finally
        {
            if (!_closing)
            {
                _host.IsHitTestVisible = true;
                _normalPage.IsEnabled = _settingsPage.IsEnabled = true;
            }
            _exitPending = false;
        }
    }

    internal void ConfigureInputRegions()
    {
        if (IsPreviewMode) return;
        var input = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        input.ClearAllRegionRects();
        var handle = CurrentDragHandle;
        if (handle.IsLoaded && PanelRoot.XamlRoot is not null && handle.ActualWidth > 0 && handle.ActualHeight > 0)
        {
            try
            {
                var transform = handle.TransformToVisual(PanelRoot);
                var pos = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
                var scale = PanelRoot.XamlRoot.RasterizationScale;
                int x = (int)Math.Round(pos.X * scale);
                int y = (int)Math.Round(pos.Y * scale);
                int w = (int)Math.Round(handle.ActualWidth * scale);
                int h = (int)Math.Round(handle.ActualHeight * scale);
                if (w > 0 && h > 0)
                {
                    input.SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption, [new Windows.Graphics.RectInt32(x, y, w, h)]);
                }
            }
            catch
            {
            }
        }
    }

    private void OutsideCardTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_isSettingsActive || IsDialogOpen || !ViewModel.IsEditing) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is MemoCard or ButtonBase or ScrollBar || _normalPage.OwnsEditorInput(node)) return;
        ViewModel.FinishEditingExcept();
    }

    private void ConfigureToolWindow()
    {
        try { if (AppWindow.IsShownInSwitchers != UiTest) AppWindow.IsShownInSwitchers = UiTest; } catch { }
        if (UiTest) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var current = NativeMethods.GetWindowLongPtr(hwnd, -20).ToInt64();
        var next = (current | 0x80L) & ~0x40000L; // TOOLWINDOW, never APPWINDOW
        var style = NativeMethods.GetWindowLongPtr(hwnd, -16).ToInt64();
        var borderless = style & ~0xC40000L; // No caption, dialog frame, or native sizing insets.
        if (current != next || style != borderless)
        {
            NativeMethods.SetWindowLongPtr(hwnd, -20, (nint)next);
            NativeMethods.SetWindowLongPtr(hwnd, -16, (nint)borderless);
            NativeMethods.SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37);
        }
    }

    public void NavigateToSettings()
    {
        StopFeatureGuide();
        if (IsPreviewMode) ExitPreview();
        if (_isSettingsActive) return;
        ViewModel.FinishEditingExcept();
        _isSettingsActive = true;
        Main.IsSettingsOpen = true;
        _settingsPage.RefreshFromSettings();
        _normalHeader.Visibility = Visibility.Collapsed;
        _normalPage.Visibility = Visibility.Collapsed;
        _settingsHeader.Visibility = Visibility.Visible;
        _settingsPage.Visibility = Visibility.Visible;
        FadeIn(_settingsPage);
        _previewView.Visibility = Visibility.Collapsed;
        ConfigureInputRegions();
        // Let layout and input run before taking the save snapshot. Navigation does
        // not depend on the disk write; FlushAsync retains serialized writes/errors.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            async () => await _save.FlushAsync());
    }

    public void NavigateToMain()
    {
        var returning = _isSettingsActive;
        _isSettingsActive = false;
        Main.IsSettingsOpen = false;
        _settingsHeader.Visibility = Visibility.Collapsed;
        _settingsPage.Visibility = Visibility.Collapsed;
        _normalHeader.Visibility = Visibility.Visible;
        _normalPage.Visibility = Visibility.Visible;
        if (returning) FadeIn(_normalPage);
        _previewView.Visibility = Visibility.Collapsed;
        ConfigureInputRegions();
    }

    private Grid CreateHeader()
    {
        var header = new Grid { Height = 44, Padding = new Thickness(8, 0, 8, 0), ColumnSpacing = 4 };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        header.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("ms-appx:///Views/HeaderToggleColors.xaml") });
        var add = _addButton = CaptionButton(AppIcons.Add, Loc.Get("BtnAddMemo"));
        add.Style = (Style)Application.Current.Resources["AddAction"];
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TodayViewModel.IsEditing))
                add.Style = (Style)Application.Current.Resources[ViewModel.IsEditing ? "CaptionButtonStyle" : "AddAction"];
        };
        add.Click += (_, _) => ViewModel.NewMemoCommand.Execute(null);
        ToolTipService.SetToolTip(add, Loc.Get("BtnAddMemo") + " (Ctrl+N)");
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var tabSurface = new Border { Style = (Style)Application.Current.Resources["TabSurface"], Child = tabs };
        _viewSelector = tabSurface;

        ToggleButton Tab(string label, string name)
        {
            var button = new ToggleButton { Content = Loc.Get(label), Style = (Style)Application.Current.Resources["ViewTab"] };
            AutomationProperties.SetName(button, Loc.Get(name));
            tabs.Children.Add(button);
            return button;
        }
        var notes = Tab("TaskNotesShort", "TaskCurrentView");
        var archive = Tab("TaskArchiveShort", "TaskArchiveView");
        void SelectTab(bool archived)
        {
            ViewModel.ShowArchived = archived;
            notes.IsChecked = !archived;
            archive.IsChecked = archived;
        }
        notes.Click += (_, _) => SelectTab(false);
        archive.Click += (_, _) => SelectTab(true);
        SelectTab(ViewModel.ShowArchived);
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TodayViewModel.LastOperation) && ViewModel.LastOperation == UndoOperation.Archive)
                FadeIn(archive);
        };
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        navigation.Children.Add(add);
        navigation.Children.Add(tabSurface);
        header.Children.Add(navigation);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(DragHandle, Loc.Get("DragMainHandle"));
        Grid.SetColumn(DragHandle, 1);
        DragHandle.Loaded += (_, _) => ConfigureInputRegions();
        DragHandle.SizeChanged += (_, _) => ConfigureInputRegions();
        header.Children.Add(DragHandle);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var updateBtn = _updateButton = CaptionButton(AppIcons.Download, Loc.Get("TitleBarUpdateReadyToolTip"));
        updateBtn.Visibility = Visibility.Collapsed;
        if (updateBtn.Content is FontIcon uIcon)
        {
            uIcon.Style = (Style)Application.Current.Resources["AccentIconStyle"];
        }

        var updateFlyout = new Flyout();
        var flyoutStack = new StackPanel { Spacing = 8, Width = 230, Padding = new Thickness(4) };
        var flyoutHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var downloadIcon = AppIcons.Create(AppIcons.Download);
        downloadIcon.Style = (Style)Application.Current.Resources["AccentIconStyle"];
        flyoutHeader.Children.Add(downloadIcon);
        flyoutHeader.Children.Add(new TextBlock { Text = Loc.Get("UpdateFlyoutTitle"), FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        flyoutStack.Children.Add(flyoutHeader);

        _updateFlyoutDesc = new TextBlock
        {
            Text = Loc.Format("UpdateFlyoutDesc", UpdateService.CachedResult?.LatestVersion ?? ""),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };
        flyoutStack.Children.Add(_updateFlyoutDesc);

        var flyoutGrid = new Grid { Margin = new Thickness(0, 4, 0, 0), ColumnSpacing = 8 };
        flyoutGrid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        flyoutGrid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });

        var restartBtn = new Button
        {
            Content = Loc.Get("UpdateFlyoutRestartButton"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            FontSize = 12
        };
        restartBtn.Click += (_, _) =>
        {
            updateFlyout.Hide();
            UpdateService.ApplyUpdateAndRestart();
        };
        var laterBtn = new Button
        {
            Content = Loc.Get("UpdateFlyoutLaterButton"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 12
        };
        laterBtn.Click += (_, _) => updateFlyout.Hide();

        Grid.SetColumn(restartBtn, 0);
        Grid.SetColumn(laterBtn, 1);
        flyoutGrid.Children.Add(restartBtn);
        flyoutGrid.Children.Add(laterBtn);
        flyoutStack.Children.Add(flyoutGrid);

        updateFlyout.Content = flyoutStack;
        updateBtn.Click += (_, _) =>
        {
            if (UpdateService.Status == UpdateStatus.ReadyToInstall) updateFlyout.ShowAt(updateBtn);
            else NavigateToSettings();
        };

        var settings = _settingsButton = CaptionButton(AppIcons.Settings, Loc.Get("BtnSettings"));
        settings.Click += (_, _) => NavigateToSettings();
        var hide = CaptionButton("\uE921", Loc.Get("BtnHide"));
        hide.Click += (_, _) => HidePanel();
        _pin = new ToggleButton { Style = (Style)Application.Current.Resources["IconToggleButtonStyle"], Width = 28, Height = 28 };
        _pin.Click += (_, _) =>
        {
            var desired = _pin.IsChecked == true;
            if (Main.Topmost == desired) ApplyTopmost();
            else Main.Topmost = desired;
        };
        UpdatePinVisual();
        actions.Children.Add(_pin);
        var preview = _previewButton = CaptionButton(AppIcons.Preview, Loc.Get("BtnPreview"));
        preview.Click += async (_, _) => await EnterPreviewAsync();
        actions.Children.Add(preview);
        actions.Children.Add(updateBtn);
        actions.Children.Add(settings);

        var overflow = _overflowButton = CaptionButton(AppIcons.More, Loc.Get("WindowActions"));
        var menu = new MenuFlyout();
        MenuFlyoutItem MenuItem(string key, string glyph)
        {
            var item = new MenuFlyoutItem { Text = Loc.Get(key), Icon = AppIcons.Create(glyph) };
            menu.Items.Add(item);
            return item;
        }
        var previewItem = MenuItem("BtnPreview", AppIcons.Preview);
        previewItem.Click += (_, _) => DispatcherQueue.TryEnqueue(async () => await EnterPreviewAsync());
        var settingsItem = MenuItem("BtnSettings", AppIcons.Settings);
        settingsItem.Click += (_, _) => NavigateToSettings();
        var updateItem = MenuItem("TitleBarUpdateReadyToolTip", AppIcons.Download);
        updateItem.Click += (_, _) => NavigateToSettings();
        MenuItem("SearchNotes", "\uE721").Click += (_, _) => DispatcherQueue.TryEnqueue(_normalPage.OpenSearch);
        var clearItem = MenuItem("BtnClearArchive", AppIcons.Delete);
        clearItem.Click += async (_, _) => await PromptClearArchivedAsync();
        overflow.Flyout = menu;
        actions.Children.Add(overflow);
        actions.Children.Add(hide);
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);
        void UpdateHeaderLayout()
        {
            var compact = header.ActualWidth < 364;
            preview.Visibility = settings.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            previewItem.Visibility = settingsItem.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            var update = UpdateService.Status is UpdateStatus.ReadyToInstall or UpdateStatus.Downloading;
            updateBtn.Visibility = update && !compact ? Visibility.Visible : Visibility.Collapsed;
            updateItem.Visibility = update && compact ? Visibility.Visible : Visibility.Collapsed;
            if (update) updateItem.Text = Loc.Get(UpdateService.Status == UpdateStatus.Downloading
                ? "TitleBarUpdateDownloadingToolTip" : "TitleBarUpdateReadyToolTip");
            clearItem.Visibility = ViewModel.ShowArchived ? Visibility.Visible : Visibility.Collapsed;
            overflow.Visibility = Visibility.Visible;
        }
        _updateHeaderLayout = UpdateHeaderLayout;
        header.SizeChanged += (_, _) => UpdateHeaderLayout();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TodayViewModel.ShowArchived)) return;
            SelectTab(ViewModel.ShowArchived);
            UpdateHeaderLayout();
        };
        UpdateHeaderLayout();
        return header;
    }

    private async Task PromptClearArchivedAsync()
    {
        if (!ViewModel.Memos.Any(m => m.IsArchived)) return;

        var dialog = new ContentDialog
        {
            XamlRoot = PanelRoot.XamlRoot,
            Title = Loc.Get("ClearArchiveConfirmTitle"),
            Content = Loc.Get("ClearArchiveConfirmMessage"),
            PrimaryButtonText = Loc.Get("BtnClear"),
            CloseButtonText = Loc.Get("BtnCancel"),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = _host.RequestedTheme
        };

        Main.IsDialogOpen = true;
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                ViewModel.ClearArchived();
            }
        }
        finally
        {
            Main.IsDialogOpen = false;
        }
    }

    private Grid CreateSettingsHeader()
    {
        var header = new Grid { Height = 44, Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed };
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var backBtn = CaptionButton(AppIcons.Back, Loc.Get("BtnBack"));
        backBtn.Click += (_, _) => NavigateToMain();
        header.Children.Add(backBtn);

        SettingsDragHandle.Children.Add(new TextBlock
        {
            Text = Loc.Get("SettingsTitle"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            IsHitTestVisible = false
        });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SettingsDragHandle, Loc.Get("DragSettingsHandle"));
        Grid.SetColumn(SettingsDragHandle, 1);
        SettingsDragHandle.Loaded += (_, _) => ConfigureInputRegions();
        SettingsDragHandle.SizeChanged += (_, _) => ConfigureInputRegions();
        header.Children.Add(SettingsDragHandle);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var hide = CaptionButton("\uE921", Loc.Get("BtnHide"));
        hide.Click += (_, _) => HidePanel();
        actions.Children.Add(hide);
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);

        return header;
    }

    private void UpdatePinVisual()
    {
        if (_pin is null) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var pinned = hwnd != 0 && !IsPreviewMode ? IsTopmost(hwnd) : Main.Topmost;
        _pin.IsChecked = pinned;
        var glyph = pinned ? AppIcons.Pinned : AppIcons.Pin;
        if (_pin.Content is not FontIcon icon || icon.Glyph != glyph) _pin.Content = AppIcons.Create(glyph, 15);
        ToolTipService.SetToolTip(_pin, Loc.Get("BtnPin"));
        AutomationProperties.SetName(_pin, Loc.Get("BtnPin"));
    }

    private static Button CaptionButton(string glyph, string label)
    {
        var icon = AppIcons.Create(glyph, 14);
        var button = new Button
        {
            Content = icon,
            Width = 28,
            Height = 28,
            Style = (Style)Application.Current.Resources["CaptionButtonStyle"]
        };
        ToolTipService.SetToolTip(button, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private void UpdateStatusChanged(UpdateStatus status) => DispatcherQueue.TryEnqueue(() => { if (!_closing) UpdateTitleBarUpdateBadge(); });

    private void UpdateTitleBarUpdateBadge()
    {
        if (_updateButton is null) return;
        var isReady = UpdateService.Status == UpdateStatus.ReadyToInstall;
        var isDownloading = UpdateService.Status == UpdateStatus.Downloading;

        if (isReady)
        {
            _updateButton.Visibility = Visibility.Visible;
            var label = Loc.Get("TitleBarUpdateReadyToolTip");
            ToolTipService.SetToolTip(_updateButton, label);
            AutomationProperties.SetName(_updateButton, label);
            if (_updateFlyoutDesc is not null)
            {
                _updateFlyoutDesc.Text = Loc.Format("UpdateFlyoutDesc", UpdateService.CachedResult?.LatestVersion ?? "");
            }
        }
        else if (isDownloading)
        {
            _updateButton.Visibility = Visibility.Visible;
            var label = Loc.Get("TitleBarUpdateDownloadingToolTip");
            ToolTipService.SetToolTip(_updateButton, label);
            AutomationProperties.SetName(_updateButton, label);
        }
        else
        {
            _updateButton.Visibility = Visibility.Collapsed;
        }
        _updateHeaderLayout?.Invoke();
    }

    private void InitializeShell()
    {
        if (_dock is not null) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ConfigureInputRegions();
        _dock = new(this, hwnd);
        ApplyTopmost();
        _tray = new(hwnd);
        _tray.OpenRequested += ShowPanel;
        _tray.CaptureRequested += QuickCapture;
        _tray.HideRequested += () => { ExitPreview(); _dock.Hide(); };
        _tray.PreviewRequested += async () => { if (IsPreviewMode) ShowPanel(); else await EnterPreviewAsync(); };
        _tray.IsPreview = () => IsPreviewMode;
        _tray.SettingsRequested += () => { ShowPanel(); NavigateToSettings(); };
        _tray.ExitRequested += RequestExit;
        _hotkey = new(hwnd, () =>
        {
            if (!Settings.ShortcutStartsCapture) ShowPanel();
            else QuickCapture(NativeMethods.GetForegroundWindow());
        });
        ViewModel.ShortcutUnavailable = !_hotkey.TryRegister(Settings.GlobalShortcut);
        StartBackgroundUpdateCheck();
        StartFeatureGuide();
    }

    private void StartBackgroundUpdateCheck()
    {
        if (!Main.AutoCheckUpdate) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(3500);
            var result = await Shell.UpdateService.CheckForUpdatesAsync();
            if (result.HasUpdate)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_isSettingsActive)
                    {
                        _settingsPage.DisplayUpdateResult(result);
                    }
                    if (_settingsButton is not null)
                    {
                        ToolTipService.SetToolTip(_settingsButton, Loc.Format("SettingsUpdateAvailable", result.LatestVersion));
                    }
                    UpdateTitleBarUpdateBadge();
                });

                if (Main.AutoDownloadUpdate)
                {
                    await Shell.UpdateService.DownloadUpdateAsync(result);
                }
            }
        });
    }

    public void ApplyAppearance()
    {
        var targetTheme = Settings.Appearance.Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        _host.RequestedTheme = targetTheme;
        if (_settingsHeader is not null) _settingsHeader.RequestedTheme = targetTheme;
        if (_normalHeader is not null) _normalHeader.RequestedTheme = targetTheme;
        if (_settingsPage is not null)
        {
            _settingsPage.RequestedTheme = targetTheme;
        }
        if (IsPreviewMode)
        {
            var pOpacity = Math.Clamp(Settings.Appearance.PreviewOpacity, .4, 1);
            _previewView.Opacity = 1;
            _host.Opacity = pOpacity;
            _previewInput?.Position();
        }
        else
        {
            _host.Opacity = 1;
        }
        ApplyMaterial();
    }

    private void ApplyMaterial()
    {
        var a = Settings.Appearance;
        if (IsPreviewMode) { _material.Visibility = Visibility.Collapsed; _solid.Visibility = Visibility.Collapsed; return; }

        var supported = a.Backdrop == BackdropType.Acrylic
            ? Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported()
            : a.Backdrop != BackdropType.Solid && Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();

        _solid.Visibility = supported ? Visibility.Collapsed : Visibility.Visible;
        _material.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
        _solid.Opacity = _material.Opacity = 1;
        // Theme changes are handled by the built-in backdrop. Do not disconnect and
        // reconnect its target from inside ActualThemeChanged.
        var kind = supported ? a.Backdrop : BackdropType.Solid;
        if (_materialKind != kind)
        {
            _material.SystemBackdrop = kind switch
            {
                BackdropType.Mica => new MicaBackdrop(),
                BackdropType.MicaAlt => new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt },
                BackdropType.Acrylic => new DesktopAcrylicBackdrop(),
                _ => null
            };
            _materialKind = kind;
        }
    }
}
