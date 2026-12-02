using System.ComponentModel;
using System.Text.RegularExpressions;
using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace FloatTodo.WinUI.Views;

public sealed partial class MemoCard : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(MemoViewModel), typeof(MemoCard),
        new PropertyMetadata(null, (d, e) => ((MemoCard)d).Attach(e.NewValue as MemoViewModel)));

    public MemoViewModel? ViewModel
    {
        get => (MemoViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private MemoViewModel? _vm;
    private readonly List<Run> _runs = [];
    private string? _renderedText;
    private MainViewModel? _contextOwner;
    private MemoViewModel? _timeAfterClose;
    private (string Text, int Start, int Length)? _pasteStart;
    private bool _pointerOver, _focusWithin, _composing, _linkInvoked;

    [GeneratedRegex(@"https?://[^\s\u4e00-\u9fa5]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public MemoCard()
    {
        InitializeComponent();
        Loaded += (_, _) => { Attach(ViewModel); LabelContainer(); };
        AddHandler(TappedEvent, new TappedEventHandler(OnCardTapped), true);
        BodyEditor.TextCompositionStarted += (_, _) => _composing = true;
        BodyEditor.TextCompositionEnded += (_, _) => _composing = false;
        BodyEditor.Paste += (_, _) =>
        {
            if (_vm?.IsEditing == true && !_vm.IsArchived)
                _pasteStart = (BodyEditor.Text, BodyEditor.SelectionStart, BodyEditor.SelectionLength);
        };
        BodyEditor.TextChanged += AfterTextChanged;
        BodyEditor.SelectionChanged += (_, _) =>
        {
            if (_vm?.IsEditing == true && BodyEditor.FocusState != FocusState.Unfocused)
                _vm.EditorSelection = (BodyEditor.SelectionStart, BodyEditor.SelectionLength);
        };
        AutomationProperties.SetName(BodyEditor, Loc.Get("TaskText"));
        AutomationProperties.SetHelpText(BodyEditor, Loc.Get("TaskKeyboardHelp"));
        CopyMenuItem.Text = Loc.Get("TaskCopyContent");
    }

    // A recycled item may receive its old Unloaded event after the new Loaded event.
    // The ListView owns this subscription lifetime along with the container.
    internal void ContainerChanged(MemoViewModel? item, bool recycling)
    {
        if (recycling)
        {
            _timeAfterClose = null;
            CardFlyout.Hide();
            _pointerOver = _focusWithin = false;
            Attach(null);
        }
        else if (ReferenceEquals(ViewModel, item))
        {
            Attach(item);
        }
    }

    private void Attach(MemoViewModel? target)
    {
        if (_vm == target) return;
        if (_vm is not null) _vm.PropertyChanged -= OnChanged;
        _vm = target;
        _pasteStart = null;
        _composing = _linkInvoked = false;
        _renderedText = null;
        if (target is null) return;
        target.PropertyChanged += OnChanged;
        Bindings.Update();
        RefreshMode();
        RefreshCommands();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MemoViewModel.IsEditing) or nameof(MemoViewModel.IsExpanded)) RefreshMode();
        if (e.PropertyName == nameof(MemoViewModel.Text) && _vm?.IsEditing == false) RenderPreview();
        if (e.PropertyName is nameof(MemoViewModel.IsArchived) or nameof(MemoViewModel.HasTime)
            or nameof(MemoViewModel.HasContent) or nameof(MemoViewModel.IsFocus) or nameof(MemoViewModel.ArchivedAt)) RefreshCommands();
    }

    private void RefreshMode()
    {
        var editing = _vm!.IsEditing;
        var outline = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(EditOutline);
        outline.StopAnimation("Opacity"); outline.Opacity = 1;
        Editor.IsTabStop = !editing;
        BodyEditor.Visibility = EditOutline.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        DisplayText.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        DisplayText.MaxLines = _vm.IsExpanded ? 0 : 4;
        if (!editing) RenderPreview();
        UpdateExpandAction();
        if (IsLoaded) LabelContainer();
        RefreshArchiveAction();
    }

    private void LabelContainer()
    {
        for (var node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not ListViewItem item) continue;
            AutomationProperties.SetLabeledBy(item, _vm?.IsEditing == true ? BodyEditor : DisplayText);
            return;
        }
    }

    private void RenderPreview()
    {
        var text = _vm!.Text;
        if (_renderedText == text) return;
        _renderedText = text;
        // The native editor represents each paragraph break with one UTF-16 character.
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        PreviewParagraph.Inlines.Clear();
        _runs.Clear();
        var start = 0;
        foreach (Match match in UrlRegex().Matches(text))
        {
            AddRun(text[start..match.Index]);
            var url = match.Value.TrimEnd('.', ',', ';', '!', '?', ')', ']', '}', '>', '。', '，', '！', '？', '）', '】');
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                var link = new Hyperlink { NavigateUri = uri };
                link.Click += (_, _) =>
                {
                    _linkInvoked = true;
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _linkInvoked = false);
                };
                PreviewParagraph.Inlines.Add(link);
                AddRun(url, link);
            }
            else AddRun(url);
            start = match.Index + url.Length;
        }
        AddRun(text[start..]);
    }

    private void AddRun(string text, Hyperlink? link = null)
    {
        if (text.Length == 0) return;
        var run = new Run { Text = text };
        (link?.Inlines ?? PreviewParagraph.Inlines).Add(run);
        _runs.Add(run);
    }

    private void DisplayTrimChanged(RichTextBlock sender, IsTextTrimmedChangedEventArgs args) => UpdateExpandAction();
    private void UpdateExpandAction()
    {
        if (ExpandButton is null || _vm is null) return;
        ExpandButton.Visibility = !_vm.IsEditing && (_vm.IsExpanded || DisplayText.IsTextTrimmed) ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Content = Loc.Get(_vm.IsExpanded ? "CollapseText" : "ExpandText");
    }
    private void ToggleExpanded(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.IsExpanded = !_vm.IsExpanded;
    }

    private void AfterTextChanged(object sender, TextChangedEventArgs args)
    {
        if (_pasteStart is not { } paste || _vm is not { IsEditing: true } vm) return;
        _pasteStart = null;
        var text = BodyEditor.Text;
        var length = text.Length - (paste.Text.Length - paste.Length);
        if (length <= 0 || !text.AsSpan().StartsWith(paste.Text.AsSpan(0, paste.Start))
            || !text.AsSpan().EndsWith(paste.Text.AsSpan(paste.Start + paste.Length))) return;
        static string Normalize(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');
        var expected = Normalize(text);
        var start = Normalize(text[..paste.Start]).Length;
        var inserted = Normalize(text.Substring(paste.Start, length));
        var count = TodayViewModel.PasteLines(inserted).Length;
        if (count > 1) DispatcherQueue.TryEnqueue(() => App.CurrentWindow?.OfferSplit(vm, expected, start, inserted.Length, count));
    }

    internal void Reveal()
    {
        Editor.Focus(FocusState.Programmatic);
        if (new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(EditOutline);
            using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = TimeSpan.FromMilliseconds(850);
            fade.InsertKeyFrame(0, 1); fade.InsertKeyFrame(.55f, 1); fade.InsertKeyFrame(1, 0);
            EditOutline.Visibility = Visibility.Visible;
            visual.StartAnimation("Opacity", fade);
            var target = _vm;
            DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(900);
                if (_vm == target && !target!.IsEditing) EditOutline.Visibility = Visibility.Collapsed;
            });
        }
    }

    private int CaretAt(Point point)
    {
        var position = DisplayText.GetPositionFromPoint(point);
        if (position is null) return point.Y < 0 ? 0 : BodyEditor.Text.Length;
        var start = 0;
        foreach (var run in _runs)
        {
            // TextPointer offsets include inline formatting boundaries. TextBox offsets do not.
            if (position.Offset <= run.ContentEnd.Offset)
                return start + Math.Clamp(position.Offset - run.ContentStart.Offset, 0, run.Text.Length);
            start += run.Text.Length;
        }
        return start;
    }

    internal bool IsComposing => _composing;

    internal void FocusEditor(int? caret = null)
    {
        if (_vm?.IsEditing != true || !IsLoaded) return;
        var (start, length) = _vm.EditorSelection;
        start = Math.Clamp(caret ?? start, 0, BodyEditor.Text.Length);
        length = caret.HasValue ? 0 : Math.Clamp(length, 0, BodyEditor.Text.Length - start);
        BodyEditor.Select(start, length);
        BodyEditor.Focus(FocusState.Programmatic);
        if (BodyEditor.SelectionStart != start || BodyEditor.SelectionLength != length)
            BodyEditor.Select(start, length);
    }

    private void BeginEdit(int caret)
    {
        if (_vm is null) return;
        var target = _vm;
        target.BeginEditCommand.Execute(null);
        if (_vm == target) FocusEditor(caret);
    }

    private void OnCardTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_vm?.IsEditing != false || _linkInvoked) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != this; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase) return;
        BeginEdit(CaretAt(e.GetPosition(DisplayText)));
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Editor) && _vm?.IsEditing == false && e.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            BeginEdit(BodyEditor.Text.Length);
            e.Handled = true;
        }
    }

    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_vm?.IsEditing != true || _composing) return;
        var ctrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
        if (e.Key != VirtualKey.Escape && !(e.Key == VirtualKey.Enter && ctrl)) return;
        var next = e.Key == VirtualKey.Enter && (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
        var vm = _vm;
        if (next || e.Key == VirtualKey.Escape) vm.FinishEdit(); else vm.SubmitEdit();
        if (next) vm.RequestNextTask();
        else if (_vm == vm && IsLoaded) Editor.Focus(FocusState.Keyboard);
        e.Handled = true;
    }

    private void RefreshCommands()
    {
        if (_vm is null) return;
        ArchiveMenuItem.Text = Loc.Get(_vm.IsArchived ? "TaskRestore" : "TaskCompleteArchive");
        var glyph = _vm.IsArchived ? AppIcons.Back : AppIcons.Archive;
        if (ArchiveButton.Content is not FontIcon icon || icon.Glyph != glyph)
        {
            ArchiveButton.Content = AppIcons.Create(glyph);
            ArchiveMenuItem.Icon = AppIcons.Create(glyph);
        }
        ToolTipService.SetToolTip(ArchiveButton, ArchiveMenuItem.Text);
        AutomationProperties.SetName(ArchiveButton, ArchiveMenuItem.Text);
        FocusMark.Visibility = _vm.IsFocus && !_vm.IsArchived ? Visibility.Visible : Visibility.Collapsed;
        FocusMenuItem.Text = Loc.Get(_vm.IsFocus ? "UnfocusTask" : "FocusTask");
        FocusMenuItem.Visibility = _vm.IsArchived ? Visibility.Collapsed : Visibility.Visible;
        FocusMenuItem.IsEnabled = _vm.HasContent;
        ArchiveStamp.Visibility = _vm.IsArchived ? Visibility.Visible : Visibility.Collapsed;
        ArchiveStamp.Text = _vm.ArchivedAt is { } stamp ? Loc.Format("ArchivedOn", stamp.ToLocalTime().ToString("g")) : Loc.Get("ArchivedShort");
        SetTimeMenuItem.Text = Loc.Get(_vm.HasTime ? "TaskChangeTime" : "TaskSetTime");
        SetTimeMenuItem.IsEnabled = CopyMenuItem.IsEnabled = _vm.HasContent;
        RefreshArchiveAction();
    }

    private void RefreshArchiveAction()
    {
        ExactTime.Visibility = _focusWithin && _vm is { HasTime: true, IsArchived: false } ? Visibility.Visible : Visibility.Collapsed;
        var visible = _vm?.IsEditing == false && (_pointerOver || _focusWithin);
        ArchiveButton.Visibility = _vm?.IsEditing == true ? Visibility.Collapsed : Visibility.Visible;
        ArchiveButton.Opacity = visible ? 1 : 0;
        ArchiveButton.IsHitTestVisible = visible;
    }

    private void CardPointerEntered(object sender, PointerRoutedEventArgs e) { _pointerOver = true; RefreshArchiveAction(); }
    private void CardPointerExited(object sender, PointerRoutedEventArgs e) { _pointerOver = false; RefreshArchiveAction(); }
    private void CardGotFocus(object sender, RoutedEventArgs e) { _focusWithin = true; RefreshArchiveAction(); }
    private void CardLostFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            while (focused is not null && focused != Card) focused = VisualTreeHelper.GetParent(focused);
            _focusWithin = focused == Card;
            RefreshArchiveAction();
        });
    }

    private void OnCardFlyoutOpening(object? sender, object e)
    {
        if (App.CurrentWindow?.Main is { IsDialogOpen: false } main)
        {
            main.IsDialogOpen = true;
            _contextOwner = main;
        }
    }

    private void OnCardFlyoutClosed(object? sender, object e)
    {
        if (_contextOwner is { } main) main.IsDialogOpen = false;
        _contextOwner = null;
        var task = _timeAfterClose;
        _timeAfterClose = null;
        if (task is not null)
            DispatcherQueue.TryEnqueue(() => { if (IsLoaded && task == _vm) TaskTimeFlyout.Open(task, Editor, () => FocusEditor()); });
        else if (_vm?.IsEditing == true) FocusEditor();
    }

    private void SetTimeFromMenu(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (_contextOwner is null) TaskTimeFlyout.Open(_vm, Editor, () => FocusEditor());
        else { _timeAfterClose = _vm; CardFlyout.Hide(); }
    }

    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (_vm?.HasContent != true) return;
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(_vm.Text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }
}
