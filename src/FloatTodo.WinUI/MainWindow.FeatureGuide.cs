using FloatTodo.Core.Services;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FloatTodo.WinUI;

public sealed partial class MainWindow
{
    private Flyout? _featureTip;
    private IReadOnlyList<FeatureGuideStep>? _guideSteps;
    private int _guideRevision;
    internal bool IsFeatureGuideOpen => _guideSteps is { Count: > 0 };

    private void StartFeatureGuide(bool replay = false)
    {
        StopFeatureGuide();
        Settings.FeatureGuide ??= new();
        Settings.FeatureGuide.SeenFeatureIds ??= [];
        _guideSteps = replay ? FeatureGuideService.Steps
            : FeatureGuideService.GetPendingSteps(Settings.FeatureGuide, _isFirstRun);
        if (_guideSteps.Count == 0) { _guideSteps = null; return; }
        if (!replay && _isFirstRun) Settings.FeatureGuide.IsIntroductionInProgress = true;
        var revision = ++_guideRevision;
        _dock?.Show();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            async () =>
            {
                // Let activation and the first window frame finish before native
                // popup placement reads the anchor's screen coordinates.
                await Task.Delay(350);
                ShowFeatureGuideStep(0, revision);
            });
    }

    private void ShowFeatureGuideStep(int index, int revision)
    {
        if (_closing || revision != _guideRevision || _guideSteps is null) return;
        var steps = _guideSteps;
        var step = steps[index];
        var (target, titleKey, bodyKey) = step.Feature switch
        {
            FeatureGuideFeature.NewMemo => ((FrameworkElement?)_addButton, "GuideNewMemoTitle", "GuideNewMemoBody"),
            FeatureGuideFeature.ArchiveTabs => ((FrameworkElement?)_viewSelector, "GuideArchiveTitle", "GuideArchiveBody"),
            _ => ((FrameworkElement?)(_previewButton?.Visibility == Visibility.Visible ? _previewButton : _overflowButton), "GuidePreviewTitle", "GuidePreviewBody")
        };
        if (target is null || !target.IsLoaded || _isSettingsActive || IsPreviewMode)
        {
            StopFeatureGuide();
            return;
        }
        var isLast = index == steps.Count - 1;
        // TeachingTip's popup placement is unreliable in this transparent,
        // borderless window. Use the same native Flyout as the update controls.
        var content = new StackPanel { Width = 230, Spacing = 10, RequestedTheme = PanelRoot.ActualTheme };
        content.Children.Add(new TextBlock { Text = Loc.Get(titleKey), FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = Loc.Get(bodyKey), FontSize = 13, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = Loc.Format("GuideProgress", index + 1, steps.Count),
            FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var buttons = new Grid { ColumnSpacing = 8 };
        buttons.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var skip = new Button { Content = Loc.Get("GuideSkip"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        var next = new Button { Content = Loc.Get(isLast ? "GuideDone" : "GuideNext"), FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        buttons.Children.Add(skip);
        Grid.SetColumn(next, 1);
        buttons.Children.Add(next);
        content.Children.Add(buttons);
        AutomationProperties.SetName(content, Loc.Get(titleKey));
        var tip = _featureTip = new Flyout { Content = content, LightDismissOverlayMode = LightDismissOverlayMode.Off };
        var advance = false;
        tip.Opened += (_, _) =>
        {
            if (revision != _guideRevision) return;
            FeatureGuideService.MarkSeen(Settings.FeatureGuide, step);
            _settingsStore.SaveSettingsImmediately(Settings);
        };
        next.Click += (_, _) => { advance = true; tip.Hide(); };
        skip.Click += (_, _) => tip.Hide();
        tip.Closed += (_, _) =>
        {
            if (revision != _guideRevision) return;
            _featureTip = null;
            if (advance && !isLast)
            {
                DispatcherQueue.TryEnqueue(() => ShowFeatureGuideStep(index + 1, revision));
                return;
            }
            // Skip/light-dismiss completes the remaining steps, too. A settings/preview
            // navigation or window close instead leaves unseen steps for later.
            FeatureGuideService.Complete(Settings.FeatureGuide, steps);
            _guideSteps = null;
            _settingsStore.SaveSettingsImmediately(Settings);
        };
        tip.ShowAt(target, new FlyoutShowOptions
        {
            Placement = step.Feature == FeatureGuideFeature.DesktopPreview
                ? Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight
                : Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft
        });
    }

    private void StopFeatureGuide()
    {
        ++_guideRevision;
        _guideSteps = null;
        var tip = _featureTip;
        _featureTip = null;
        tip?.Hide();
    }
}
