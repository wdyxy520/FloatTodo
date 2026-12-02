using FloatTodo.Core.Models;
using FloatTodo.Core.Windowing;
using FloatTodo.WinUI.Animation;
using FloatTodo.WinUI.Interop;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;

namespace FloatTodo.WinUI.Windowing;

internal sealed class DockController : IDisposable
{
    private readonly MainWindow _window;
    private readonly nint _hwnd;
    private readonly WindowPlacementService _placement;
    private readonly EdgeHandleController _edge = new();
    private readonly PanelAnimationController _animation;
    private readonly WindowMessageHook _hook;
    private readonly DispatcherQueueTimer _leaveTimer, _intent;
    private readonly DockSession _session = new();
    private bool _hidden, _disposed, _explicitHide, _waitForEntry;
    private long? _outsideSince;
    private static readonly TimeSpan LeaveDelay = TimeSpan.FromMilliseconds(450);
    private readonly WindowDragController _drag;

    public DockSide Side => _session.Side;
    public bool IsHidden => _hidden || _explicitHide;
    public bool IsInteracting => _drag.IsInteracting;

    public DockController(MainWindow window, nint hwnd)
    {
        _window = window;
        _hwnd = hwnd;
        _placement = new(window, hwnd);
        _animation = new(window.PanelRoot);
        _hook = new(hwnd);

        _intent = window.DispatcherQueue.CreateTimer();
        _intent.IsRepeating = false;
        _intent.Interval = TimeSpan.FromMilliseconds(60);
        _intent.Tick += (_, _) => { NativeMethods.GetCursorPos(out var p); if (_edge.Contains(p.X, p.Y)) Show(); };
        _edge.Hovered += () => { if (!_intent.IsRunning) _intent.Start(); };

        _leaveTimer = window.DispatcherQueue.CreateTimer();
        _leaveTimer.IsRepeating = false;
        _leaveTimer.Interval = LeaveDelay;
        _leaveTimer.Tick += (_, _) => UpdatePollState();

        _drag = new(window, _placement, this);

        _placement.Restore(window.Settings.Window);
        _session.TransitionRequested += Transition;
        _session.SetSide(window.Settings.Window.DockSide);
        SyncDockSideToRoot();
        UpdatePollState();

        window.PanelRoot.PointerEntered += (_, _) =>
        {
            _outsideSince = null;
            if (!_explicitHide && _session.State == PanelState.Hiding) Show();
            UpdatePollState();
        };

        window.PanelRoot.PointerExited += (_, _) =>
        {
            UpdatePollState();
        };

        _hook.Filter = (msg, wp, lp) =>
        {
            if (msg == 0x216) // WM_MOVING
            {
                _placement.HandleNativeMoving(lp);
                return 1;
            }
            return null;
        };

        _hook.Message += (msg, _, _) =>
        {
            if (msg == 0x231) { BeginDrag(); _placement.BeginNativeDrag(); }
            else if (msg == 0x232) { var side = _placement.EndNativeDrag(); EndDrag(side); }
            else if (msg == 0x2E0 || msg == 0x7E) window.DispatcherQueue.TryEnqueue(() => { if (_disposed) return; _placement.Place(Side); if (_hidden) _edge.Show(_placement.Bounds, Side); Save(); });
        };
    }

    private void SyncDockSideToRoot()
    {
        _window.PanelRoot.DockSide = Side;
    }

    public void Show(bool activate = false)
    {
        _explicitHide = false;
        _waitForEntry = activate;
        _session.RequestVisible(true);
        if (!_hidden) _window.ApplyTopmost();
        if (activate) NativeMethods.SetForegroundWindow(_hwnd);
        UpdatePollState();
    }

    public void Hide(bool explicitRequest = true)
    {
        if (_window.IsPreviewMode) return;
        _outsideSince = null;
        _explicitHide = explicitRequest;
        _leaveTimer.Stop();
        _session.RequestVisible(false);
    }

    public void SuspendForPreview()
    {
        _intent.Stop();
        _leaveTimer.Stop();
        _edge.Hide();
        _session.RequestVisible(true, animate: false);
    }

    public void ResumeFromPreview()
    {
        _session.RequestVisible(true, animate: false);
        UpdatePollState();
    }

    public void AlignToEdge() => _placement.Place(Side);

    public void BeginDrag()
    {
        _intent.Stop();
        _leaveTimer.Stop();
        _edge.Hide();
        _session.BeginDrag();
    }

    public void EndDrag(DockSide side)
    {
        _session.SetSide(side);
        SyncDockSideToRoot();
        if (side != DockSide.None)
        {
            _placement.Place(side);
        }
        Save();
        UpdatePollState();
    }

    public void SetSide(DockSide side)
    {
        _placement.Place(side);
        _session.SetSide(side);
        SyncDockSideToRoot();
        Save();
        UpdatePollState();
    }

    private void Transition(PanelTransition request)
    {
        if (_disposed) return;
        if (request.Visible)
        {
            if (_hidden)
            {
                _placement.Place(Side);
                _animation.SetHidden(Side);
                _window.ApplyTopmost(showWithoutActivation: true);
                _hidden = false;
                UpdatePollState();
            }
            // Keep the hit-testable edge until the main window has submitted its next XAML frame.
            EventHandler<object>? firstFrame = null;
            firstFrame = (_, _) => { CompositionTarget.Rendering -= firstFrame; if (!_disposed && _session.DesiredVisible) _edge.Hide(); };
            CompositionTarget.Rendering += firstFrame;
        }
        else { _edge.Show(_placement.Bounds, Side); }
        _animation.Run(request.Visible, Side, request.Animate, () =>
        {
            if (_disposed || !_session.Complete(request)) return;
            if (!request.Visible) { _window.AppWindow.Hide(); _hidden = true; }
            else _edge.Hide();
            Save();
            UpdatePollState();
        });
    }

    public void UpdatePollState()
    {
        if (_disposed) return;
        _leaveTimer.Stop();
        if (_hidden || _window.IsPreviewMode || Side == DockSide.None || !_window.Settings.Window.AutoHide ||
            _session.State is PanelState.Hiding or PanelState.Dragging)
        {
            _outsideSince = null;
            return;
        }
        // An unactivated edge reveal can miss XAML PointerExited. Sample the real cursor
        // only while the dock is visible, and require a full uninterrupted leave interval.
        var delay = LeaveDelay;
        if (NativeMethods.GetCursorPos(out var p))
        {
            var inside = _placement.Bounds.Contains(new(p.X, p.Y)) || _edge.Contains(p.X, p.Y);
            if (inside) _waitForEntry = false;
            if (inside || _waitForEntry || _window.ViewModel.IsEditing || _window.IsDialogOpen ||
                _window.Main.IsSettingsOpen || _window.IsFeatureGuideOpen || IsInteracting ||
                (_window.PanelRoot.XamlRoot is { } root && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Count > 0))
                _outsideSince = null;
            else
            {
                _outsideSince ??= System.Diagnostics.Stopwatch.GetTimestamp();
                delay -= System.Diagnostics.Stopwatch.GetElapsedTime(_outsideSince.Value);
                if (delay <= TimeSpan.Zero) { Hide(false); return; }
            }
        }
        _leaveTimer.Interval = delay < TimeSpan.FromMilliseconds(10) ? TimeSpan.FromMilliseconds(10) : delay;
        _leaveTimer.Start();
    }

    private void Save()
    {
        _placement.Save(_window.Settings.Window, Side);
        _window.Settings.Window.DockState = _hidden ? DockState.DockedHidden : Side == DockSide.None ? DockState.Floating : DockState.DockedVisible;
        _window.SaveSettings();
    }

    public void Dispose()
    {
        _disposed = true;
        _drag.Dispose();
        _leaveTimer?.Stop();
        _intent?.Stop();
        _hook.Dispose();
        _edge.Dispose();
    }
}
