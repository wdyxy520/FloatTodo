using FloatTodo.WinUI.Shell;
using System.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using FloatTodo.ViewModels;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FloatTodo.WinUI.Views;

public sealed partial class MainPage : Page
{
    private TodayViewModel? _vm;
    public TodayViewModel? ViewModel => _vm;

    public MainPage()
    {
        InitializeComponent();
        SearchBox.TextCompositionStarted += (_, _) => _searchComposing = true;
        SearchBox.TextCompositionEnded += (_, _) => _searchComposing = false;
        ReminderInfo.Closed += (_, _) => { if (_vm is not null) _vm.ReminderMessage = ""; };
        RetryButton.Content = Loc.Get("RetrySave");
        SaveLabel.Text = Loc.Get("TaskSaveContent");
        ToolTipService.SetToolTip(DoneButton, Loc.Get("CardDoneTooltip"));
        AutomationProperties.SetName(DoneButton, Loc.Get("CardDoneTooltip"));
        AutomationProperties.SetName(MoreButton, Loc.Get("TaskMoreActions"));
        ToolTipService.SetToolTip(MoreButton, Loc.Get("TaskMoreActions"));
        DataContextChanged += (_, _) => Attach();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        SizeChanged += (_, _) => UpdateFooter();
    }
    private void Detach()
    {
        _undoTimer?.Stop();
        if (_vm is not null)
        {
            _vm.NewEditorRequested -= NewEditorRequested;
            ObserveEditor(null);
            _vm.PropertyChanged -= ViewModel_PropertyChanged;
            _vm = null;
            Bindings.Update();
        }
    }
    private void Attach()
    {
        var target = DataContext as TodayViewModel ?? Ioc.Default.GetService<TodayViewModel>();
        if (_vm == target) return;
        Detach();
        _vm = target;
        if (_vm is not null)
        {
            _vm.NewEditorRequested += NewEditorRequested;
            ObserveEditor(_vm.EditingMemo);
            _vm.PropertyChanged += ViewModel_PropertyChanged;
        }
        Bindings.Update();
        UpdateEmptyState();
        UpdateOperation();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TodayViewModel.LastOperation)) UpdateOperation();
        if (e.PropertyName == nameof(TodayViewModel.Query) && SearchBox.Text != _vm?.Query) SearchBox.Text = _vm?.Query ?? "";
        if (e.PropertyName == nameof(TodayViewModel.SearchBoth)) BothLists.IsChecked = _vm?.SearchBoth;
        if (e.PropertyName == nameof(TodayViewModel.EditingMemo)) ObserveEditor(_vm?.EditingMemo);
        if (e.PropertyName == nameof(TodayViewModel.SaveErrorMessage)) SaveErrorInfo.IsOpen = !string.IsNullOrEmpty(_vm?.SaveErrorMessage);
        if (e.PropertyName == nameof(TodayViewModel.ReminderMessage)) ReminderInfo.IsOpen = !string.IsNullOrEmpty(_vm?.ReminderMessage);
        if (e.PropertyName is nameof(TodayViewModel.ShowArchived) or nameof(TodayViewModel.HasVisibleMemos)) UpdateEmptyState();
    }
    private async void RetrySave_Click(object sender, RoutedEventArgs e)
    {
        if (App.CurrentWindow is { } window) await window.RetrySaveAsync();
    }

    private readonly Windows.UI.ViewManagement.UISettings _motion = new();
    private MemoViewModel? _editor, _pendingFocus, _menuEditor;
    private MainViewModel? _menuOwner;

    private void ObserveEditor(MemoViewModel? editor)
    {
        if (_editor == editor) return;
        if (_editor is not null) _editor.PropertyChanged -= EditorChanged;
        _editor = editor;
        ClearSplit();
        _pendingFocus = null;
        if (editor is null)
        {
            // Switching directly between cards keeps the command surface in the same place.
            DispatcherQueue.TryEnqueue(() => { if (_editor is null) EditFooter.Visibility = Visibility.Collapsed; });
            return;
        }
        if (EditFooter.Visibility != Visibility.Visible)
        {
            EditFooter.Visibility = Visibility.Visible;
            if (IsLoaded && _motion.AnimationsEnabled)
            {
                var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(EditFooter);
                using var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
                fade.Duration = TimeSpan.FromMilliseconds(120);
                fade.InsertKeyFrame(0, 0);
                fade.InsertKeyFrame(1, 1);
                visual.StartAnimation("Opacity", fade);
            }
        }
        editor.PropertyChanged += EditorChanged;
        UpdateFooter();
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MemoViewModel.Text) && _editor?.Text != _split?.Expected) ClearSplit();
        if (e.PropertyName is nameof(MemoViewModel.HasTime) or nameof(MemoViewModel.IsArchived) or nameof(MemoViewModel.IsFocus) or nameof(MemoViewModel.HasContent)) UpdateFooter();
    }

    private void UpdateFooter()
    {
        if (_editor is null) return;
        var label = Loc.Get(_editor.HasTime ? "TaskChangeTime" : "TaskSetTime");
        TimeLabel.Text = ActualWidth is > 0 and < 310 ? Loc.Get("ShortTime") : label;
        DoneGlyph.Visibility = ActualWidth is > 0 and < 310 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(TimeButton, label);
        ToolTipService.SetToolTip(TimeButton, label);
        MoreFocus.Text = Loc.Get(_editor.IsFocus ? "UnfocusTask" : "FocusTask");
        MoreFocus.Visibility = _editor.IsArchived ? Visibility.Collapsed : Visibility.Visible;
        MoreFocus.IsEnabled = _editor.HasContent;
        MoreArchive.Text = Loc.Get(_editor.IsArchived ? "TaskRestore" : "TaskCompleteArchive");
        MoreArchive.Icon = AppIcons.CreateArchiveAction(_editor.IsArchived);
    }

    private MemoCard? RealizedCard(MemoViewModel vm) =>
        (CardsList.ContainerFromItem(vm) as ListViewItem)?.ContentTemplateRoot as MemoCard;

    private void NewEditorRequested(MemoViewModel vm)
    {
        if (SearchBar.Visibility == Visibility.Visible) DismissSearch(restoreScroll: false);
        _pendingFocus = vm;
        CardsList.ScrollIntoView(vm, ScrollIntoViewAlignment.Leading);
        if (RealizedCard(vm) is { IsLoaded: true } card) FocusRequestedCard(card);
        // Activation and list realization can restore focus to the previous item
        // after Loaded. Retry only for the same draft, without resetting live input.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_editor != vm || !vm.IsEditing || !IsLoaded || App.CurrentWindow?.IsDialogOpen != false) return;
            if (RealizedCard(vm) is { IsLoaded: true } current && current.ViewModel == vm)
            {
                _pendingFocus = null;
                if (!current.HasEditorFocus) current.FocusEditor();
            }
        });
    }

    private void FocusRequestedCard(MemoCard card)
    {
        if (_pendingFocus is null || _pendingFocus != card.ViewModel || !_pendingFocus.IsEditing) return;
        _pendingFocus = null;
        card.FocusEditor();
    }

    private void CardLoaded(object sender, RoutedEventArgs e)
    {
        var card = (MemoCard)sender;
        FocusRequestedCard(card);
        if (_reveal is not null && card.ViewModel == _reveal) { _reveal = null; card.Reveal(); }
    }

    private void RestoreEditor(MemoViewModel? vm)
    {
        if (vm is not null && _editor == vm) RealizedCard(vm)?.FocusEditor();
    }

    private void MoreOpening(object? sender, object e)
    {
        if (App.CurrentWindow?.Main is { IsDialogOpen: false } main)
        {
            _menuEditor = _editor;
            _menuOwner = main;
            main.IsDialogOpen = true;
        }
    }

    private void MoreClosed(object? sender, object e)
    {
        if (_menuOwner is { } main) main.IsDialogOpen = false;
        _menuOwner = null;
        RestoreEditor(_menuEditor);
        _menuEditor = null;
    }

    private void SetTime_Click(object sender, RoutedEventArgs e)
    {
        if (_editor is { } vm) TaskTimeFlyout.Open(vm, TimeButton, () => RestoreEditor(vm));
    }

    internal bool IsComposing => _searchComposing || _editor is not null && RealizedCard(_editor)?.IsComposing == true;

    internal bool OwnsEditorInput(DependencyObject node) => node == EditFooter;

    private void UpdateEmptyState()
    {
        if (_vm is null) return;
        var hasItems = _vm.VisibleMemos.Count > 0;
        EmptyStatePanel.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        if (!hasItems)
        {
            if (_vm.HasQuery)
            {
                EmptyStateIcon.Glyph = "\uE721";
                EmptyStateText.Text = Loc.Get("NoResults");
            }
            else if (_vm.ShowArchived)
            {
                EmptyStateIcon.Glyph = AppIcons.Archive;
                EmptyStateText.Text = Loc.Get("EmptyArchive");
            }
            else
            {
                EmptyStateIcon.Glyph = AppIcons.Checklist;
                EmptyStateText.Text = Loc.Get("EmptyNotes");
            }
        }
    }

    private void CardsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is MemoCard card)
            card.ContainerChanged(args.Item as MemoViewModel, args.InRecycleQueue);
    }

    private void CardsList_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (_vm is null) return;
        var node = e.OriginalSource as DependencyObject;
        while (node is not null && node != CardsList)
        {
            if (node is ListViewItem or MemoCard) return;
            node = VisualTreeHelper.GetParent(node);
        }
        _vm.NewMemoCommand.Execute(null);
        e.Handled = true;
    }
    private void CardsList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (_vm?.CanReorderMemos != true)
        {
            e.Cancel = true;
            return;
        }
        DragContext.ActiveSource = sender;
    }

    private void CardsList_DragEnter(object sender, DragEventArgs e)
    {
        if (_vm?.CanReorderMemos != true || !ReferenceEquals(DragContext.ActiveSource, sender))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
            e.DragUIOverride.IsCaptionVisible = false;
            e.DragUIOverride.IsGlyphVisible = false;
            e.Handled = true;
        }
    }

    private void CardsList_DragOver(object sender, DragEventArgs e)
    {
        if (_vm?.CanReorderMemos != true || !ReferenceEquals(DragContext.ActiveSource, sender))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
            e.DragUIOverride.IsCaptionVisible = false;
            e.DragUIOverride.IsGlyphVisible = false;
            e.Handled = true;
        }
    }

    private void CardsList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        DragContext.ActiveSource = null;
        _vm?.SyncSavedMemosOrder();
    }
}
