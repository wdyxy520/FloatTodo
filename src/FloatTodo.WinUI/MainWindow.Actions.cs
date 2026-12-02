using FloatTodo.Core.Models;
using FloatTodo.ViewModels;
using FloatTodo.WinUI.Interop;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FloatTodo.WinUI;

public sealed partial class MainWindow
{
    private Guid? _pendingReminder;
    private nint _returnWindow;
    private uint _returnProcess;
    private bool _captureWasHidden, _captureWasPreview;
    private MemoViewModel? _captureMemo;
    internal string MemoPath { get; }
    internal (Guid Id, long Token)? LastReminder { get; private set; }
    internal void OfferSplit(MemoViewModel task, string expected, int start, int length, int count) =>
        _normalPage.OfferSplit(task, expected, start, length, count);

    internal void OpenShortcutSettings()
    {
        NavigateToSettings();
        DispatcherQueue.TryEnqueue(_settingsPage.FocusShortcut);
    }

    internal bool SetShortcut(ShortcutChord chord)
    {
        if (_hotkey?.TryRegister(chord.ToString()) != true) return false;
        Settings.GlobalShortcut = chord.ToString();
        ViewModel.ShortcutUnavailable = false;
        SaveSettings();
        return true;
    }

    private void QuickCapture(nint previous)
    {
        if (IsDialogOpen || _exitPending) return;
        var own = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (previous != own)
        {
            _captureWasHidden = _dock?.IsHidden == true;
            _captureWasPreview = IsPreviewMode;
            _returnWindow = previous;
            NativeMethods.GetWindowThreadProcessId(previous, out _returnProcess);
        }
        ShowPanel();
        NavigateToMain();
        ViewModel.NewMemoCommand.Execute(null);
        _captureMemo = ViewModel.EditingMemo;
    }

    private async void ReturnAfterCapture(MemoViewModel task)
    {
        if (_captureMemo != task) return;
        _captureMemo = null;
        var target = _returnWindow;
        var expectedPid = _returnProcess;
        _returnWindow = 0;
        if (target == 0 || !await _save.FlushAsync()) return;
        NativeMethods.GetWindowThreadProcessId(target, out var pid);
        if (pid != expectedPid || pid == 0 || NativeMethods.GetForegroundWindow() != WinRT.Interop.WindowNative.GetWindowHandle(this)) return;
        if (!NativeMethods.SetForegroundWindow(target)) return;
        if (_captureWasPreview) await EnterPreviewAsync();
        else if (_captureWasHidden) _dock?.Hide(true);
    }

    internal void HandleReminder(Guid id, string action, long token)
    {
        if (_closing || _exitPending) return;
        var task = ViewModel.Memos.FirstOrDefault(m => m.Id == id);
        if (action is "snooze" or "complete")
        {
            if (task?.MatchesReminder(token) != true) return;
            if (action == "snooze") task.SnoozeReminder(token, DateTimeOffset.Now);
            else task.CompleteReminder(token);
            if (LastReminder == (id, token)) ViewModel.ReminderMessage = "";
            _ = _save.FlushAsync();
            return;
        }
        if (Main.IsDialogOpen) { _pendingReminder = id; return; }
        ShowPanel();
        NavigateToMain();
        if (task is not null)
        {
            if (LastReminder?.Id == id) ViewModel.ReminderMessage = "";
            DispatcherQueue.TryEnqueue(() => _normalPage.RevealTask(task));
        }
        else
        {
            LastReminder = null;
            _normalPage.SetReminderActions(false);
            ViewModel.ReminderMessage = Loc.Get("MissingReminder");
        }
    }

    private void AttachListShortcuts()
    {
        void Add(VirtualKey key, Func<bool> handle)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, args) =>
            {
                if (!_isSettingsActive && !IsPreviewMode && !IsDialogOpen && !_exitPending && !_normalPage.IsComposing)
                    args.Handled = handle();
            };
            PanelRoot.KeyboardAccelerators.Add(accelerator);
        }
        Add(VirtualKey.F, () => { _normalPage.OpenSearch(); return true; });
        Add(VirtualKey.Z, () =>
        {
            if (ViewModel.IsEditing || !ViewModel.UndoCommand.CanExecute(null)) return false;
            var node = FocusManager.GetFocusedElement(PanelRoot.XamlRoot) as DependencyObject;
            for (; node is not null; node = VisualTreeHelper.GetParent(node))
                if (node is TextBox) return false;
            ViewModel.UndoCommand.Execute(null);
            return true;
        });
    }

    private static void FadeIn(UIElement element)
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(140);
        fade.InsertKeyFrame(0, .42f);
        fade.InsertKeyFrame(1, 1);
        visual.StartAnimation("Opacity", fade);
    }
}
