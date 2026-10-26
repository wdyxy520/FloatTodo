using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatTodo.Core.Models;
using FloatTodo.Core.Services;

namespace FloatTodo.ViewModels;

public sealed partial class TodayViewModel : ObservableObject
{
    public ObservableCollection<MemoViewModel> Memos { get; } = [];
    public ObservableCollection<MemoViewModel> VisibleMemos { get; } = [];
    public ObservableCollection<MemoViewModel> SavedMemos { get; } = [];
    [ObservableProperty] private bool showArchived;
    [ObservableProperty] private double currentFontSize = 14;
    private PreviewContent _previewContent;
    public PreviewContent PreviewContent
    {
        get => _previewContent;
        set { _previewContent = value == PreviewContent.Timed ? PreviewContent.Timed : PreviewContent.All; RefreshCollections(); }
    }
    partial void OnShowArchivedChanged(bool value) { FinishEditingExcept(); RefreshCollections(); }
    public event Action? SaveRequested;
    public event Action? ScheduleRefreshRequested;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string reminderMessage = "";
    public bool IsEditing => Memos.Any(m => m.IsEditing);
    public bool CanReorderMemos => !IsEditing;
    public bool HasVisibleMemos => VisibleMemos.Count > 0;

    public void UpdateFontSize(double fontSize)
    {
        CurrentFontSize = fontSize;
        foreach (var m in Memos)
        {
            m.BodyFontSize = fontSize;
        }
    }

    public TodayViewModel(IEnumerable<Memo> memos)
    {
        var items = memos.ToList();
        if (items.Any(m => m.IsChecklist || m.Title.Length > 0)) items = MemoMigration.Flatten(items);
        if (items.Select(m => m.Order).Distinct().Count() != items.Count)
            for (var i = 0; i < items.Count; i++) items[i].Order = i;
        foreach (var memo in items.OrderBy(m => m.Order)) Memos.Add(Wrap(memo));
        Memos.CollectionChanged += (_, _) => RefreshCollections();
        RefreshCollections();
    }

    private MemoViewModel Wrap(Memo model)
    {
        var vm = new MemoViewModel(
            model,
            contentChanged: () => SaveRequested?.Invoke(),
            structureChanged: () => { RefreshCollections(); ScheduleRefreshRequested?.Invoke(); SaveRequested?.Invoke(); },
            Edit,
            Delete)
        {
            BodyFontSize = CurrentFontSize
        };
        vm.NextTaskRequested += () => NewMemo();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MemoViewModel.IsEditing)) NotifyEditing();
        };
        return vm;
    }
    private void RefreshCollections()
    {
        SyncCollection(VisibleMemos, Memos.Where(m => m.IsArchived == ShowArchived).ToArray());
        SyncCollection(SavedMemos, Memos.Where(m => !m.IsArchived && (PreviewContent != PreviewContent.Timed || m.HasTime)).ToArray());
        OnPropertyChanged(nameof(HasVisibleMemos));
    }
    private static void SyncCollection(ObservableCollection<MemoViewModel> collection, MemoViewModel[] desired)
    {
        var included = desired.ToHashSet();
        foreach (var item in collection.Where(m => !included.Contains(m)).ToArray()) collection.Remove(item);
        for (var i = 0; i < desired.Length; i++)
        {
            if (i < collection.Count && collection[i] == desired[i]) continue;
            var old = collection.IndexOf(desired[i]);
            if (old < 0) collection.Insert(i, desired[i]);
            else if (old != i) collection.Move(old, i);
        }
    }
    private void NotifyEditing()
    {
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(CanReorderMemos));
    }
    public void FinishEditingExcept(MemoViewModel? selected = null)
    {
        foreach (var memo in Memos.Where(m => m.IsEditing && m != selected).ToArray()) memo.FinishEdit();
    }
    public void Edit(MemoViewModel selected)
    {
        FinishEditingExcept(selected);
        selected.ViewMode = MemoViewMode.Editing;
    }
    private void Delete(MemoViewModel memo)
    {
        Memos.Remove(memo);
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    [RelayCommand] private void NewMemo()
    {
        ShowArchived = false;
        var empty = Memos.FirstOrDefault(m => m.IsEmptyNew);
        if (empty is not null)
        {
            Edit(empty);
            empty.TriggerReuseFeedback();
            return;
        }
        FinishEditingExcept();
        var memo = Wrap(new Memo { Order = Memos.Count == 0 ? 0 : Memos.Min(m => m.Order) - 1 });
        memo.IsNew = true;
        memo.ViewMode = MemoViewMode.Editing;
        Memos.Insert(0, memo);
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    public void MoveMemo(MemoViewModel memo, int targetIndex)
    {
        var oldIndex = VisibleMemos.IndexOf(memo);
        if (oldIndex < 0 || targetIndex < 0 || targetIndex >= VisibleMemos.Count || oldIndex == targetIndex) return;
        VisibleMemos.Move(oldIndex, targetIndex);
        SyncSavedMemosOrder();
    }
    public void SyncSavedMemosOrder()
    {
        var ordered = Memos.ToArray();
        var visibleIndex = 0;
        for (var i = 0; i < ordered.Length; i++)
            if (ordered[i].IsArchived == ShowArchived) ordered[i] = VisibleMemos[visibleIndex++];
        // Assign before moving: CollectionChanged refreshes the displayed views.
        for (var i = 0; i < ordered.Length; i++) ordered[i].Order = i;
        for (var i = 0; i < ordered.Length; i++)
            if (Memos[i] != ordered[i]) Memos.Move(Memos.IndexOf(ordered[i]), i);
        SaveRequested?.Invoke();
    }
    [RelayCommand]
    public void ClearArchived()
    {
        var archived = Memos.Where(m => m.IsArchived).ToList();
        if (archived.Count == 0) return;
        foreach (var m in archived)
        {
            Memos.Remove(m);
        }
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    public List<Memo> Snapshot() => Memos.Select(m => m.Snapshot()).ToList();
}
