using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FloatTodo.Core.Models;
using FloatTodo.ViewModels;
using FloatTodo.WinUI.Shell;

namespace FloatTodo.WinUI.Views;

public sealed partial class DesktopPreviewView : UserControl
{
    private ObservableCollection<MemoViewModel>? _items;
    public DesktopPreviewView() => InitializeComponent();

    internal void SetActive(bool active)
    {
        if (_items is not null) _items.CollectionChanged -= OnItemsChanged;
        var vm = (TodayViewModel)DataContext;
        _items = active ? vm.SavedMemos : null;
        PreviewList.ItemsSource = _items;
        if (_items is null) return;
        _items.CollectionChanged += OnItemsChanged;
        EmptyLabel.Text = Loc.Get(vm.PreviewContent == PreviewContent.Timed ? "EmptyTimedPreview" : "EmptyNotes");
        UpdateEmpty();
    }
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateEmpty();
    private void UpdateEmpty() => EmptySurface.Visibility = _items?.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
}
