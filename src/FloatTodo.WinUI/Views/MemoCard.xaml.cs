using System.Text.RegularExpressions;
using System.ComponentModel;
using FloatTodo.ViewModels;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using FloatTodo.WinUI.Shell;

namespace FloatTodo.WinUI.Views;

public sealed partial class MemoCard : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(MemoViewModel), typeof(MemoCard),
        new PropertyMetadata(null, (d, e) => ((MemoCard)d).OnViewModelChanged(e.NewValue as MemoViewModel)));
    public MemoViewModel? ViewModel
    {
        get => (MemoViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }
    private MemoViewModel? _vm;
    private readonly Animation.EditAreaTransition _editTransition;
    private readonly RectangleGeometry _actionsClip = new();
    private MainViewModel? _moreFlyoutMain, _cardFlyoutMain;
    private bool _focusToEndOnEdit = true;
    private bool _composing;
    private bool _pointerOver, _focusWithin;
    private bool _hyperlinkClicked;
    [GeneratedRegex(@"https?://[^\s\u4e00-\u9fa5\r\n]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public MemoCard()
    {
        InitializeComponent();
        _editTransition = new(EditorActions);
        EditorActions.Clip = _actionsClip;
        EditorActions.SizeChanged += (_, e) => _actionsClip.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => { CardFlyout.Hide(); MoreFlyout.Hide(); _pointerOver = _focusWithin = false; _editTransition.Stop(); Detach(); };
        DataContextChanged += (_, _) => Attach();
        AddHandler(TappedEvent, new TappedEventHandler(OnCardTapped), true);
        BodyEditor.TextCompositionStarted += (_, _) => _composing = true;
        BodyEditor.TextCompositionEnded += (_, _) => _composing = false;
        ToolTipService.SetToolTip(MoreButton, Loc.Get("TaskMoreActions"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(MoreButton, Loc.Get("TaskMoreActions"));
        SaveButtonLabel.Text = Loc.Get("TaskSaveContent");
        ToolTipService.SetToolTip(DoneButton, Loc.Get("CardDoneTooltip"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(DoneButton, Loc.Get("CardDoneTooltip"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(BodyEditor, Loc.Get("TaskText"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(BodyEditor, Loc.Get("TaskKeyboardHelp"));
        ActualThemeChanged += (_, _) => Refresh();
    }
    private void OnViewModelChanged(MemoViewModel? vm) { DataContext = vm; Attach(); }
    private void Attach()
    {
        var target = ViewModel ?? DataContext as MemoViewModel;
        if (_vm == target) return;
        Detach();
        _vm = target;
        if (_vm is null) return;
        _vm.PropertyChanged += Update;
        _vm.ReuseFeedbackRequested += OnReuseFeedback;
        Bindings.Update();
        Refresh();
        if (_vm.IsEditing) QueueFocus();
    }
    private void Detach()
    {
        _composing = false;
        if (_vm is null) return;
        _vm.PropertyChanged -= Update;
        _vm.ReuseFeedbackRequested -= OnReuseFeedback;
        _vm = null;
    }
    private void Update(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MemoViewModel.IsEditing) or nameof(MemoViewModel.HasTime)
            or nameof(MemoViewModel.IsOverdue) or nameof(MemoViewModel.Text)
            or nameof(MemoViewModel.IsArchived)) Refresh();
        if (e.PropertyName == nameof(MemoViewModel.IsEditing) && _vm?.IsEditing == true) QueueFocus();
    }
    private void Refresh()
    {
        if (_vm is null) return;
        UpdateDisplayText(_vm.Text);
        Editor.IsTabStop = !_vm.IsEditing;
        _editTransition.SetExpanded(_vm.IsEditing);
        var archiveLabel = Loc.Get(_vm.IsArchived ? "TaskRestore" : "TaskCompleteArchive");
        ArchiveMenuItem.Text = archiveLabel;
        MoreArchiveMenuItem.Text = archiveLabel;
        var archiveGlyph = _vm.IsArchived ? AppIcons.Back : AppIcons.Archive;
        if (ArchiveButton.Content is not FontIcon archiveIcon || archiveIcon.Glyph != archiveGlyph)
        {
            ArchiveButton.Content = AppIcons.CreateArchiveAction(_vm.IsArchived);
            ArchiveMenuItem.Icon = AppIcons.CreateArchiveAction(_vm.IsArchived);
            MoreArchiveMenuItem.Icon = AppIcons.CreateArchiveAction(_vm.IsArchived);
        }
        ToolTipService.SetToolTip(ArchiveButton, archiveLabel);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ArchiveButton, archiveLabel);
        RefreshArchiveAction();
        var label = Loc.Get(_vm.HasTime ? "TaskChangeTime" : "TaskSetTime");
        TimeButtonLabel.Text = label;
        SetTimeMenuItem.Text = label;
        ToolTipService.SetToolTip(TimeButton, label);
        TimeButton.IsEnabled = SetTimeMenuItem.IsEnabled = !string.IsNullOrWhiteSpace(_vm.Text);
        CopyMenuItem.Text = Loc.Get("TaskCopyContent");
        CopyMenuItem.IsEnabled = !string.IsNullOrWhiteSpace(_vm.Text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TimeButton, label);
    }
    private void QueueFocus()
    {
        var target = _vm;
        var focusToEnd = _focusToEndOnEdit;
        _focusToEndOnEdit = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || _vm != target || target?.IsEditing != true) return;
            BodyEditor.Focus(FocusState.Programmatic);
            if (focusToEnd) BodyEditor.Select(BodyEditor.Text.Length, 0);
        });
    }
    private void OnReuseFeedback()
    {
        QueueFocus();
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(CardSurface);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(300);
        animation.InsertKeyFrame(0, 1); animation.InsertKeyFrame(.5f, .45f); animation.InsertKeyFrame(1, 1);
        visual.StartAnimation("Opacity", animation);
    }
    private void OnCardTapped(object sender, TappedRoutedEventArgs e)
    {
        if (_vm?.IsEditing != false) return;
        if (_hyperlinkClicked)
        {
            _hyperlinkClicked = false;
            e.Handled = true;
            return;
        }
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != this; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase) return;
        _focusToEndOnEdit = false;
        _vm.BeginEditCommand.Execute(null);
        e.Handled = true;
    }
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Editor) && _vm?.IsEditing == false && e.Key is VirtualKey.Enter or VirtualKey.Space)
        {
            _focusToEndOnEdit = true;
            _vm.BeginEditCommand.Execute(null);
            e.Handled = true;
        }
    }
    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_vm?.IsEditing != true || _composing) return;
        if (e.Key == VirtualKey.Escape) { _vm.FinishEdit(); e.Handled = true; return; }
        var ctrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
        var shift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
        if (e.Key == VirtualKey.Enter && ctrl)
        {
            var vm = _vm;
            vm.FinishEdit();
            if (shift) vm.RequestNextTask();
            e.Handled = true;
        }
    }
    private void CardPointerEntered(object sender, PointerRoutedEventArgs e) { _pointerOver = true; RefreshArchiveAction(); }
    private void CardPointerExited(object sender, PointerRoutedEventArgs e) { _pointerOver = false; RefreshArchiveAction(); }
    private void CardGotFocus(object sender, RoutedEventArgs e) { _focusWithin = true; RefreshArchiveAction(); }
    private void CardLostFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _focusWithin = false;
            var focused = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            while (focused is not null)
            {
                if (focused == Card) { _focusWithin = true; break; }
                focused = VisualTreeHelper.GetParent(focused);
            }
            RefreshArchiveAction();
        });
    }
    private void UpdateDisplayText(string text)
    {
        DisplayText.Inlines.Clear();
        if (string.IsNullOrEmpty(text))
        {
            DisplayText.Text = "";
            return;
        }

        var matches = UrlRegex().Matches(text);
        if (matches.Count == 0)
        {
            DisplayText.Text = text;
            return;
        }

        DisplayText.Text = "";
        int lastIndex = 0;
        foreach (Match match in matches)
        {
            if (match.Index > lastIndex)
            {
                DisplayText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run 
                { 
                    Text = text[lastIndex..match.Index] 
                });
            }

            var rawUrl = match.Value;
            var trimmedUrl = rawUrl.TrimEnd('.', ',', ';', '!', '?', ')', ']', '}', '>', '。', '，', '！', '？', '）', '】');
            var trailing = rawUrl[trimmedUrl.Length..];

            if (Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var uri) && 
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                var hyperlink = new Microsoft.UI.Xaml.Documents.Hyperlink();
                hyperlink.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = trimmedUrl });
                hyperlink.Click += async (_, _) =>
                {
                    _hyperlinkClicked = true;
                    await Windows.System.Launcher.LaunchUriAsync(uri);
                    DispatcherQueue.TryEnqueue(() => _hyperlinkClicked = false);
                };
                DisplayText.Inlines.Add(hyperlink);
            }
            else
            {
                DisplayText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = trimmedUrl });
            }

            if (!string.IsNullOrEmpty(trailing))
            {
                DisplayText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = trailing });
            }

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length)
        {
            DisplayText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run 
            { 
                Text = text[lastIndex..] 
            });
        }
    }

    private void RefreshArchiveAction()
    {
        if (ArchiveButton is null) return;
        // Editing actions belong in the footer; never cover the live text editor.
        ArchiveButton.Visibility = _vm?.IsEditing == true ? Visibility.Collapsed : Visibility.Visible;
        var visible = _vm?.IsEditing == false && (_pointerOver || _focusWithin);
        ArchiveButton.Opacity = visible ? 1 : 0;
        ArchiveButton.IsHitTestVisible = visible;
    }
    private void OnCardFlyoutOpening(object? sender, object e)
    {
        Interop.NativeMethods.ResetCursor();
        if (App.CurrentWindow?.Main is { IsDialogOpen: false } main)
        {
            _cardFlyoutMain = main;
            main.IsDialogOpen = true;
        }
    }
    private void OnCardFlyoutClosed(object? sender, object e)
    {
        if (_cardFlyoutMain is { } main)
        {
            _cardFlyoutMain = null;
            main.IsDialogOpen = false;
        }
        if (_vm?.IsEditing == true) QueueFocus();
    }
    private void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || string.IsNullOrEmpty(_vm.Text)) return;
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(_vm.Text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }
    private void OnMoreFlyoutOpening(object? sender, object e)
    {
        Interop.NativeMethods.ResetCursor();
        // Preserve the editor and keep the dock visible while commands have popup focus.
        if (App.CurrentWindow?.Main is { IsDialogOpen: false } main)
        {
            _moreFlyoutMain = main;
            main.IsDialogOpen = true;
        }
    }
    private void OnMoreFlyoutClosed(object? sender, object e)
    {
        if (_moreFlyoutMain is { } main)
        {
            _moreFlyoutMain = null;
            main.IsDialogOpen = false;
        }
        if (_vm?.IsEditing == true) QueueFocus();
    }
    private void SetTime_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is null || string.IsNullOrWhiteSpace(_vm.Text) || XamlRoot?.Content is not FrameworkElement root) return;
        var main = root.DataContext as MainViewModel;
        // Keep docking and edit dismissal suspended while the flyout is open.
        main = App.CurrentWindow?.Main ?? main;
        if (main?.IsDialogOpen == true) return;
        var vm = _vm;
        if (main is not null) main.IsDialogOpen = true;
        try
        {
            var dialog = new TaskTimeFlyout(vm);
            ((FrameworkElement)dialog.Content).RequestedTheme = ActualTheme;
            dialog.Closed += (_, _) =>
            {
                if (main is not null) main.IsDialogOpen = false;
                if (_vm == vm && vm.IsEditing) QueueFocus();
            };
            dialog.ShowAt(sender is Button button ? button : Editor);
        }
        catch (Exception ex)
        {
            if (App.CurrentWindow is { } window) window.ViewModel.ErrorMessage = Loc.Get("TaskTimeError") + ex.Message;
            if (main is not null) main.IsDialogOpen = false;
        }
    }
}
