using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace FloatTodo.WinUI.Animation;

internal sealed class EditAreaTransition(FrameworkElement area)
{
    private readonly UISettings _settings = new();
    private Storyboard? _activeStoryboard;
    private bool? _expanded;

    public void SetExpanded(bool expanded)
    {
        if (_expanded == expanded) return;
        var first = _expanded is null;
        _expanded = expanded;
        AnimateTo(expanded, first);
    }

    public void UpdateHeight()
    {
        if (_expanded != true || !area.IsLoaded) return;
        AnimateTo(true, first: false);
    }

    private void AnimateTo(bool expanded, bool first)
    {
        var isCollapsed = area.Visibility == Visibility.Collapsed;
        var currentHeight = isCollapsed ? 0 : area.ActualHeight;
        var currentOpacity = isCollapsed ? 0 : area.Opacity;

        CancelActiveAnimation();

        area.IsHitTestVisible = expanded;
        area.Visibility = Visibility.Visible;

        var availableWidth = area.ActualWidth > 0
            ? area.ActualWidth
            : (area.Parent is FrameworkElement p && p.ActualWidth > 0 ? p.ActualWidth : double.PositiveInfinity);

        area.Height = double.NaN;
        area.Measure(new Windows.Foundation.Size(availableWidth, double.PositiveInfinity));
        var targetHeight = expanded ? area.DesiredSize.Height : 0;

        if (first || !area.IsLoaded || !_settings.AnimationsEnabled)
        {
            ResetState(expanded);
            return;
        }

        if (Math.Abs(targetHeight - currentHeight) < 0.5)
        {
            ResetState(expanded);
            return;
        }

        area.Height = currentHeight;
        area.Opacity = currentOpacity;

        var duration = expanded ? TimeSpan.FromMilliseconds(210) : TimeSpan.FromMilliseconds(150);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var storyboard = new Storyboard();
        var heightAnim = new DoubleAnimation
        {
            From = currentHeight,
            To = targetHeight,
            Duration = new Duration(duration),
            EnableDependentAnimation = true,
            EasingFunction = easing
        };
        Storyboard.SetTarget(heightAnim, area);
        Storyboard.SetTargetProperty(heightAnim, "Height");
        storyboard.Children.Add(heightAnim);

        var opacityAnim = new DoubleAnimation
        {
            From = currentOpacity,
            To = expanded ? 1.0 : 0.0,
            Duration = new Duration(expanded ? TimeSpan.FromMilliseconds(160) : TimeSpan.FromMilliseconds(120)),
            EasingFunction = easing
        };
        Storyboard.SetTarget(opacityAnim, area);
        Storyboard.SetTargetProperty(opacityAnim, "Opacity");
        storyboard.Children.Add(opacityAnim);

        _activeStoryboard = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (_activeStoryboard != storyboard) return;
            CancelActiveAnimation();
            ResetState(expanded);
        };
        storyboard.Begin();
    }

    private void CancelActiveAnimation()
    {
        if (_activeStoryboard is null) return;
        var sb = _activeStoryboard;
        _activeStoryboard = null;
        sb.Stop();
    }

    private void ResetState(bool expanded)
    {
        area.Height = expanded ? double.NaN : 0;
        area.Opacity = expanded ? 1 : 0;
        area.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        area.IsHitTestVisible = expanded;
    }

    public void Stop()
    {
        CancelActiveAnimation();
        if (_expanded.HasValue)
        {
            ResetState(_expanded.Value);
        }
        _expanded = null;
    }
}
