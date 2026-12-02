using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FloatTodo.WinUI.Views;

public sealed partial class MainPage
{
    private MemoViewModel? _reveal;
    private double _scrollBeforeSearch;
    private (MemoViewModel Task, string Expected, int Start, int Length)? _split;

    internal void OpenSearch()
    {
        _vm?.FinishEditingExcept();
        if (SearchBar.Visibility != Visibility.Visible) _scrollBeforeSearch = ListScroll()?.VerticalOffset ?? 0;
        SearchBar.Visibility = Visibility.Visible;
        SearchBox.Focus(FocusState.Keyboard);
        SearchBox.SelectAll();
    }

    private ScrollViewer? ListScroll()
    {
        DependencyObject? Find(DependencyObject node)
        {
            if (node is ScrollViewer) return node;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i)) is { } result) return result;
            return null;
        }
        return Find(CardsList) as ScrollViewer;
    }

    private void CloseSearch(object sender, RoutedEventArgs e) => DismissSearch(restoreScroll: true);
    private void DismissSearch(bool restoreScroll)
    {
        if (SearchBar.Visibility != Visibility.Visible) return;
        SearchBar.Visibility = Visibility.Collapsed;
        if (_vm is not null) { _vm.Query = ""; _vm.SearchBoth = false; }
        if (restoreScroll) { CardsList.Focus(FocusState.Keyboard); ListScroll()?.ChangeView(null, _scrollBeforeSearch, null, true); }
    }
    private void SearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !_searchComposing) { DismissSearch(true); e.Handled = true; }
    }
    private bool _searchComposing;
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (_vm is not null) _vm.Query = SearchBox.Text; }
    private void SearchScopeChanged(object sender, RoutedEventArgs e) { if (_vm is not null) _vm.SearchBoth = BothLists.IsChecked == true; }
    internal void RevealTask(MemoViewModel memo)
    {
        DismissSearch(false);
        if (_vm is null) return;
        _vm.FinishEditingExcept();
        _vm.ShowArchived = memo.IsArchived;
        _reveal = memo;
        CardsList.ScrollIntoView(memo, ScrollIntoViewAlignment.Leading);
        if (RealizedCard(memo) is { IsLoaded: true } card) { _reveal = null; card.Reveal(); }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _undoTimer;
    private void UpdateOperation()
    {
        var op = _vm?.LastOperation ?? UndoOperation.None;
        UndoBar.Visibility = op == UndoOperation.None ? Visibility.Collapsed : Visibility.Visible;
        OperationLabel.Text = op == UndoOperation.None ? "" : Loc.Get("Undo" + op);
        if (_undoTimer is null)
        {
            _undoTimer = DispatcherQueue.CreateTimer();
            _undoTimer.Interval = TimeSpan.FromSeconds(12);
            _undoTimer.Tick += (_, _) =>
            {
                if (UndoButton.FocusState != FocusState.Unfocused || UndoButton.IsPointerOver) return;
                UndoBar.Visibility = Visibility.Collapsed;
                _undoTimer.Stop();
            };
        }
        _undoTimer.Stop();
        if (op != UndoOperation.None) _undoTimer.Start();
    }

    internal void OfferSplit(MemoViewModel item, string expected, int start, int length, int count)
    {
        if (_editor != item || item.Text != expected) return;
        _split = (item, expected, start, length);
        SplitButton.Content = Loc.Format("SplitItems", count);
        SplitButton.Visibility = Visibility.Visible;
    }
    private void ClearSplit() { _split = null; SplitButton.Visibility = Visibility.Collapsed; }

    private async void ConfirmSplit(object sender, RoutedEventArgs e)
    {
        if (_split is not { } paste || App.CurrentWindow is not { IsDialogOpen: false } window) return;
        var lines = TodayViewModel.PasteLines(paste.Expected.Substring(paste.Start, paste.Length));
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = Loc.Format("SplitItems", lines.Length),
            Content = new ListView { ItemsSource = lines, SelectionMode = ListViewSelectionMode.None, MaxHeight = Math.Max(64, XamlRoot.Size.Height - 180) },
            PrimaryButtonText = Loc.Get("SplitConfirm"), CloseButtonText = Loc.Get("BtnCancel"), DefaultButton = ContentDialogButton.Primary
        };
        window.Main.IsDialogOpen = true;
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                _vm?.SplitPaste(paste.Task, paste.Expected, paste.Start, paste.Length);
        }
        finally { window.Main.IsDialogOpen = false; RestoreEditor(paste.Task); }
    }

    internal void SetReminderActions(bool available) => ReminderActionsButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
    private (Guid Id, long Token)? _menuReminder;
    private void ReminderMenuOpening(object sender, object args) => _menuReminder = App.CurrentWindow?.LastReminder;
    private void ReminderAction(object sender, RoutedEventArgs e)
    {
        if (_menuReminder is { } reminder && sender is MenuFlyoutItem { Tag: string action })
            App.CurrentWindow?.HandleReminder(reminder.Id, action, reminder.Token);
    }
    private void ChangeShortcut(object sender, RoutedEventArgs e) => App.CurrentWindow?.OpenShortcutSettings();
}
