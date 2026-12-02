using System;
using FloatTodo.Core.Services;
using FloatTodo.Core.Models;
using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FloatTodo.WinUI.Views;

public sealed partial class SettingsPage : Page
{
    private MainViewModel? _main;
    private bool _isInitializing;
    private bool _isRefreshingStartup;
    private bool? _wide;
    private UpdateCheckResult? _displayedRelease;

    public event Action? PeekPreviewRequested;
    public event Action? FeatureGuideRequested;

    public SettingsPage()
    {
        InitializeComponent();
        PreviewContentSelector.Header = Loc.Get("TaskPreviewContent");
        PreviewContentSelector.Items.Add(Loc.Get("TaskPreviewAll"));
        PreviewContentSelector.Items.Add(Loc.Get("TaskPreviewTimed"));
        PreviewContentSelector.Items.Add(Loc.Get("PreviewNext"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PreviewContentSelector, Loc.Get("TaskPreviewContent"));
        PreviewContentSelector.SelectionChanged += (_, _) =>
        {
            if (!_isInitializing && _main is not null && PreviewContentSelector.SelectedIndex >= 0)
                _main.PreviewContent = PreviewContentSelector.SelectedIndex switch { 1 => PreviewContent.Timed, 2 => PreviewContent.Next, _ => PreviewContent.All };
        };

        Loaded += (_, _) => UpdateAdaptiveLayout(ActualWidth);
        SizeChanged += (_, e) => UpdateAdaptiveLayout(e.NewSize.Width);
        DownloadOfficialButton.Click += async (_, _) => { if (_displayedRelease is { } r) await UpdateService.DownloadUpdateAsync(r, preferMirror: false); };
        DownloadMirrorButton.Click += async (_, _) => { if (_displayedRelease is { } r) await UpdateService.DownloadUpdateAsync(r); };
        ViewReleaseButton.Click += (_, _) => UpdateService.OpenUrl(_displayedRelease?.ReleaseUrl);

        ThemeComboBox.SelectionChanged += OnThemeChanged;
        MaterialComboBox.SelectionChanged += OnMaterialChanged;
        FontSizeSlider.ValueChanged += OnFontSizeValueChanged;
        PreviewOpacitySlider.ValueChanged += OnOpacityValueChanged;
        TopmostSwitch.Toggled += OnTopmostToggled;
        AutoHideSwitch.Toggled += OnAutoHideToggled;
        StartupSwitch.Toggled += OnStartupToggled;
        AutoCheckUpdateSwitch.Toggled += OnAutoCheckUpdateToggled;
        AutoDownloadUpdateSwitch.Toggled += OnAutoDownloadUpdateToggled;
        InstallOnExitSwitch.Toggled += OnInstallOnExitToggled;
        LanguageComboBox.SelectionChanged += OnLanguageChanged;
        PeekPreviewButton.Click += (_, _) => PeekPreviewRequested?.Invoke();
        RestartUpdateButton.Click += (_, _) => UpdateService.ApplyUpdateAndRestart();

        UpdateService.DownloadProgressChanged += OnDownloadProgressChanged;
        UpdateService.StatusChanged += OnUpdateStatusChanged;

        LanguageHint.Text = Loc.Get("LanguageRestart");
        VersionText.Text = $"FloatTodo v{UpdateService.GetCurrentVersionString()}";
        CheckUpdateButton.Click += OnCheckUpdateClicked;
        ReplayFeatureGuideButton.Click += (_, _) => FeatureGuideRequested?.Invoke();
        ExitAppButton.Content = Loc.Get("BtnExit");
        ExitAppButton.Click += (_, _) => App.CurrentWindow?.RequestExit();
    }

    internal void Disconnect()
    {
        UpdateService.DownloadProgressChanged -= OnDownloadProgressChanged;
        UpdateService.StatusChanged -= OnUpdateStatusChanged;
    }

    public void Initialize(MainViewModel main)
    {
        _main = main;
        RefreshFromSettings();
    }

    public void RefreshFromSettings()
    {
        if (_main == null) return;
        _isInitializing = true;
        try
        {
            ThemeComboBox.SelectedIndex = Math.Clamp((int)_main.Theme, 0, 2);
            MaterialComboBox.SelectedIndex = Math.Clamp((int)_main.Backdrop, 0, 3);
            var fontSizeVal = Math.Clamp(_main.FontSize, 11, 20);
            FontSizeSlider.Value = fontSizeVal;
            PreviewTitleText.FontSize = fontSizeVal;
            FontSizeValueText.Text = FormatFontSizeText(fontSizeVal);
            PreviewContentSelector.SelectedIndex = _main.PreviewContent switch { PreviewContent.Timed => 1, PreviewContent.Next => 2, _ => 0 };

            var opacityVal = Math.Clamp(_main.PreviewOpacity * 100, 40, 100);
            PreviewOpacitySlider.Value = opacityVal;
            OpacityPercentText.Text = $"{(int)opacityVal}%";
            MiniPreviewCard.Opacity = opacityVal / 100.0;

            ShortcutBox.Text = _main.Settings.GlobalShortcut;
            ShortcutBehavior.SelectedIndex = _main.Settings.ShortcutStartsCapture ? 1 : 0;
            ShortcutStatus.Text = Loc.Get(_main.Today.ShortcutUnavailable ? "ShortcutInUse" : "ShortcutAvailable");
            TopmostSwitch.IsOn = _main.Topmost;
            AutoHideSwitch.IsOn = _main.AutoHide;
            AutoCheckUpdateSwitch.IsOn = _main.AutoCheckUpdate;
            AutoDownloadUpdateSwitch.IsOn = _main.AutoDownloadUpdate;
            InstallOnExitSwitch.IsOn = _main.InstallOnExit;
            LanguageComboBox.SelectedIndex = _main.Language switch
            {
                "zh-CN" => 1,
                "en-US" => 2,
                _ => 0
            };

            RequestedTheme = _main.Theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };

            UpdateAdaptiveLayout(ActualWidth);

            if (UpdateService.CachedResult is { HasUpdate: true } cached)
            {
                DisplayUpdateResult(cached);
            }
        }
        finally
        {
            _isInitializing = false;
        }
        _ = RefreshStartupStateAsync();
    }

    private async Task RefreshStartupStateAsync()
    {
        if (_isRefreshingStartup) return;
        _isRefreshingStartup = true;
        StartupSwitch.IsEnabled = false;
        try
        {
            // Registry access must not delay the rest of the settings page.
            var enabled = await Task.Run(() => StartupService.IsEnabled);
            _isInitializing = true;
            try
            {
                StartupSwitch.IsOn = enabled;
            }
            finally
            {
                _isInitializing = false;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SettingsPage] Failed to read startup state: {ex.Message}");
        }
        finally
        {
            _isRefreshingStartup = false;
            StartupSwitch.IsEnabled = true;
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        if (ThemeComboBox.SelectedIndex >= 0)
        {
            _main.Theme = (AppTheme)ThemeComboBox.SelectedIndex;
            RequestedTheme = _main.Theme switch
            {
                AppTheme.Light => ElementTheme.Light,
                AppTheme.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    private void OnMaterialChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        if (MaterialComboBox.SelectedIndex >= 0)
        {
            _main.Backdrop = (BackdropType)MaterialComboBox.SelectedIndex;
        }
    }

    private void OnFontSizeValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        var val = e.NewValue;
        FontSizeValueText.Text = FormatFontSizeText(val);
        PreviewTitleText.FontSize = val;

        if (_isInitializing || _main == null) return;
        _main.FontSize = val;
    }

    private static string FormatFontSizeText(double val)
    {
        var size = (int)Math.Round(val);
        return size == 14 ? Loc.Format("DefaultFontSize", size) : size.ToString();
    }

    private void OnOpacityValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        OpacityPercentText.Text = $"{(int)e.NewValue}%";
        MiniPreviewCard.Opacity = e.NewValue / 100.0;

        if (_isInitializing || _main == null) return;
        _main.PreviewOpacity = e.NewValue / 100.0;
    }

    private void OnTopmostToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        _main.Topmost = TopmostSwitch.IsOn;
    }

    private void OnAutoHideToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        _main.AutoHide = AutoHideSwitch.IsOn;
    }

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        StartupService.SetEnabled(StartupSwitch.IsOn);
    }

    private void OnAutoCheckUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        _main.AutoCheckUpdate = AutoCheckUpdateSwitch.IsOn;
    }

    private void OnAutoDownloadUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        _main.AutoDownloadUpdate = AutoDownloadUpdateSwitch.IsOn;
    }

    private void OnInstallOnExitToggled(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        _main.InstallOnExit = InstallOnExitSwitch.IsOn;
    }

    private void OnDownloadProgressChanged(double progress)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (UpdateService.Status == UpdateStatus.Downloading)
            {
                UpdateProgressBar.Visibility = Visibility.Visible;
                UpdateProgressBar.Value = progress;
                if (UpdateInfoBar.IsOpen)
                {
                    UpdateInfoBar.Message = Loc.Format("UpdateDownloadingStatus", (int)progress);
                }
            }
        });
    }

    private void OnUpdateStatusChanged(UpdateStatus status)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            switch (status)
            {
                case UpdateStatus.Downloading:
                    DownloadMirrorButton.Visibility = DownloadOfficialButton.Visibility = Visibility.Collapsed;
                    UpdateProgressBar.Visibility = Visibility.Visible;
                    RestartUpdateButton.Visibility = Visibility.Collapsed;
                    if (UpdateInfoBar.IsOpen)
                    {
                        UpdateInfoBar.Message = Loc.Format("UpdateDownloadingStatus", (int)UpdateService.DownloadProgress);
                    }
                    break;
                case UpdateStatus.ReadyToInstall:
                    DownloadMirrorButton.Visibility = DownloadOfficialButton.Visibility = Visibility.Collapsed;
                    UpdateProgressBar.Visibility = Visibility.Collapsed;
                    RestartUpdateButton.Visibility = Visibility.Visible;
                    UpdateInfoBar.Severity = InfoBarSeverity.Success;
                    UpdateInfoBar.Title = Loc.Get("UpdateFlyoutTitle");
                    UpdateInfoBar.Message = Loc.Get("UpdateReadyStatus");
                    UpdateInfoBar.IsOpen = true;
                    break;
                case UpdateStatus.Failed:
                    if (UpdateService.CachedResult is { HasUpdate: true } release)
                    {
                        DisplayUpdateResult(release);
                        UpdateInfoBar.Severity = InfoBarSeverity.Warning;
                        UpdateInfoBar.Message = Loc.Get(release.Sha256 is null ? "UpdateVerificationFailed" : "UpdateDownloadFailed");
                    }
                    break;
                case UpdateStatus.Idle:
                    UpdateProgressBar.Visibility = Visibility.Collapsed;
                    break;
            }
        });
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _main == null) return;
        var selectedTag = (LanguageComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        _main.Language = selectedTag;
        Loc.SetLanguageOverride(selectedTag);
    }

    private void UpdateAdaptiveLayout(double width)
    {
        var wide = width >= 600;
        if (width <= 0 || _wide == wide) return;
        _wide = wide;
        ContentGrid.ColumnSpacing = wide ? 12 : 0;
        SecondColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(PreviewSection, wide ? 1 : 0);
        Grid.SetRow(PreviewSection, wide ? 0 : 1);
        Grid.SetRow(AppearanceSection, wide ? 1 : 2);
        Grid.SetColumn(UpdateSection, wide ? 1 : 0);
        Grid.SetRow(UpdateSection, wide ? 1 : 3);
        Grid.SetRow(DataSection, wide ? 2 : 4);
        Grid.SetColumnSpan(DataSection, wide ? 2 : 1);
    }

    public void DisplayUpdateResult(FloatTodo.Core.Services.UpdateCheckResult result)
    {
        _displayedRelease = result;
        if (result.HasUpdate)
        {
            UpdateInfoBar.Severity = InfoBarSeverity.Success;
            UpdateInfoBar.Title = Loc.Format("UpdateNewVersion", result.LatestVersion);
            UpdateInfoBar.Message = string.IsNullOrWhiteSpace(result.Changelog) ? Loc.Get("UpdateChooseDownload") : result.Changelog.Trim();

            if (UpdateService.Status == UpdateStatus.ReadyToInstall)
            {
                RestartUpdateButton.Visibility = Visibility.Visible;
                UpdateProgressBar.Visibility = Visibility.Collapsed;
            }
            else if (UpdateService.Status == UpdateStatus.Downloading)
            {
                RestartUpdateButton.Visibility = Visibility.Collapsed;
                UpdateProgressBar.Visibility = Visibility.Visible;
                UpdateProgressBar.Value = UpdateService.DownloadProgress;
            }
            else
            {
                RestartUpdateButton.Visibility = Visibility.Collapsed;
                UpdateProgressBar.Visibility = Visibility.Collapsed;
            }

            var canDownload = result.Sha256 is not null && UpdateService.Status is not (UpdateStatus.Downloading or UpdateStatus.ReadyToInstall);
            DownloadMirrorButton.Visibility = canDownload && result.MirrorDownloadUrl is not null ? Visibility.Visible : Visibility.Collapsed;
            DownloadOfficialButton.Visibility = canDownload ? Visibility.Visible : Visibility.Collapsed;
            ViewReleaseButton.Visibility = Visibility.Visible;
            if (result.Sha256 is null) UpdateInfoBar.Message = Loc.Get("UpdateVerificationFailed");
        }
        else if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            UpdateInfoBar.Severity = InfoBarSeverity.Warning;
            UpdateInfoBar.Title = Loc.Get("UpdateConnectFailed");
            UpdateInfoBar.Message = Loc.Get("UpdateConnectError");
            RestartUpdateButton.Visibility = Visibility.Collapsed;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            DownloadMirrorButton.Visibility = Visibility.Collapsed;
            DownloadOfficialButton.Visibility = Visibility.Collapsed;
            ViewReleaseButton.Visibility = Visibility.Visible;
        }
        else
        {
            UpdateInfoBar.Severity = InfoBarSeverity.Informational;
            UpdateInfoBar.Title = Loc.Get("UpdateUpToDate");
            UpdateInfoBar.Message = Loc.Format("UpdateCurrentVersion", result.CurrentVersion);
            RestartUpdateButton.Visibility = Visibility.Collapsed;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            DownloadMirrorButton.Visibility = Visibility.Collapsed;
            DownloadOfficialButton.Visibility = Visibility.Collapsed;
            ViewReleaseButton.Visibility = Visibility.Collapsed;
        }
        UpdateInfoBar.IsOpen = true;
    }

    private async void OnCheckUpdateClicked(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateProgressRing.Visibility = Visibility.Visible;
        UpdateProgressRing.IsActive = true;
        UpdateInfoBar.IsOpen = false;

        try
        {
            var result = await UpdateService.CheckForUpdatesAsync();
            DisplayUpdateResult(result);
        }
        finally
        {
            UpdateProgressRing.IsActive = false;
            UpdateProgressRing.Visibility = Visibility.Collapsed;
            CheckUpdateButton.IsEnabled = true;
        }
    }
}
