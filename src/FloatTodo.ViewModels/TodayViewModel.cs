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
    private bool _batchChanges;
    public event Action<MemoViewModel>? NewEditorRequested;
    public PreviewContent PreviewContent
    {
        get => _previewContent;
        set { _previewContent = Enum.IsDefined(value) ? value : PreviewContent.All; RefreshCollections(); }
    }
    partial void OnShowArchivedChanged(bool value) { FinishEditingExcept(); RefreshCollections(); }
    public event Action? SaveRequested;
    public event Action? ScheduleRefreshRequested;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string saveErrorMessage = "";
    [ObservableProperty] private string reminderMessage = "";
    public MemoViewModel? EditingMemo => Memos.FirstOrDefault(m => m.IsEditing);
    public bool IsEditing => EditingMemo is not null;
    public bool CanReorderMemos => !IsEditing && !HasQuery && !SearchBoth;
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
        var focus = Memos.FirstOrDefault(m => m.IsFocus && !m.IsArchived) ?? Memos.FirstOrDefault(m => m.IsFocus);
        foreach (var duplicate in Memos.Where(m => m.IsFocus && m != focus)) duplicate.SetFocus(false);
        Memos.CollectionChanged += (_, _) => { if (!_batchChanges) RefreshCollections(); };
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
        vm.Submitted += item => EditorSubmitted?.Invoke(item);
        vm.FocusRequested += ToggleFocus;
        vm.ArchiveChanging += item =>
        {
            var wasArchived = item.IsArchived;
            var stamp = item.ArchivedAt;
            Remember(wasArchived ? UndoOperation.Restore : UndoOperation.Archive, () => item.ChangeArchive(wasArchived, stamp));
        };
        vm.TimeChanging += item =>
        {
            var previous = item.Snapshot();
            Remember(UndoOperation.Schedule, () => item.RestoreSchedule(previous));
        };
        vm.NextTaskRequested += () =>
        {
            NewMemo();
            if (EditingMemo is { } next) ContinuedEditing?.Invoke(vm, next);
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MemoViewModel.IsEditing))
            {
                NotifyEditing();
                if (HasQuery && !vm.IsEditing && !_batchChanges) RefreshCollections();
            }
            if (e.PropertyName == nameof(MemoViewModel.Text) && _undoBatch?.Contains(vm) == true && !_batchChanges) ForgetUndo();
            if (e.PropertyName == nameof(MemoViewModel.HasContent) && !_batchChanges) RefreshCollections();
        };
        return vm;
    }
    private void RefreshCollections()
    {
        if (_batchChanges) return;
        var visible = Memos.Where(m => (SearchBoth || m.IsArchived == ShowArchived)
            && (!HasQuery || m.IsEditing || m.Text.Contains(Query.Trim(), StringComparison.CurrentCultureIgnoreCase)));
        SyncCollection(VisibleMemos, visible.ToArray());
        var active = Memos.Where(m => !m.IsArchived && !m.IsEmptyNew);
        var preview = PreviewContent switch
        {
            PreviewContent.Timed => active.Where(m => m.HasTime),
            PreviewContent.Next => NextTasks(active),
            _ => active
        };
        SyncCollection(SavedMemos, preview.ToArray());
        OnPropertyChanged(nameof(HasVisibleMemos));
    }
    private static void SyncCollection(ObservableCollection<MemoViewModel> collection, MemoViewModel[] desired)
    {
        if (desired.Length == 0)
        {
            if (collection.Count > 0) collection.Clear();
            return;
        }
        var included = desired.ToHashSet();
        for (var i = collection.Count - 1; i >= 0; i--)
            if (!included.Contains(collection[i])) collection.RemoveAt(i);
        for (var i = 0; i < desired.Length; i++)
        {
            if (i == collection.Count) { collection.Add(desired[i]); continue; }
            if (collection[i] == desired[i]) continue;
            var old = collection.IndexOf(desired[i]);
            if (old < 0) collection.Insert(i, desired[i]);
            else if (old != i) collection.Move(old, i);
        }
    }
    private void NotifyEditing()
    {
        OnPropertyChanged(nameof(EditingMemo));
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
        var index = Memos.IndexOf(memo);
        if (index < 0) return;
        if (!memo.IsEmptyNew)
        {
            var previous = index > 0 ? Memos[index - 1] : null;
            var next = index + 1 < Memos.Count ? Memos[index + 1] : null;
            Remember(UndoOperation.Delete, () =>
            {
                var anchor = next is null ? -1 : Memos.IndexOf(next);
                if (anchor < 0 && previous is not null && Memos.Contains(previous)) anchor = Memos.IndexOf(previous) + 1;
                memo.ViewMode = MemoViewMode.Preview;
                if (Memos.Any(m => m.IsFocus)) memo.SetFocus(false);
                Memos.Insert(anchor < 0 ? Math.Min(index, Memos.Count) : anchor, memo);
                Reindex();
            });
        }
        Memos.Remove(memo);
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    [RelayCommand] private void NewMemo()
    {
        Query = "";
        SearchBoth = false;
        ShowArchived = false;
        var empty = Memos.FirstOrDefault(m => m.IsEmptyNew);
        if (empty is not null)
        {
            Edit(empty);
            empty.TriggerReuseFeedback();
            NewEditorRequested?.Invoke(empty);
            return;
        }
        FinishEditingExcept();
        var memo = Wrap(new Memo { Order = Memos.Count == 0 ? 0 : Memos.Min(m => m.Order) - 1 });
        memo.IsNew = true;
        memo.ViewMode = MemoViewMode.Editing;
        Memos.Insert(0, memo);
        NotifyEditing();
        NewEditorRequested?.Invoke(memo);
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    public void MoveMemo(MemoViewModel memo, int targetIndex)
    {
        if (!CanReorderMemos) return;
        var oldIndex = VisibleMemos.IndexOf(memo);
        if (oldIndex < 0 || targetIndex < 0 || targetIndex >= VisibleMemos.Count || oldIndex == targetIndex) return;
        VisibleMemos.Move(oldIndex, targetIndex);
        SyncSavedMemosOrder();
    }
    public void SyncSavedMemosOrder()
    {
        if (!CanReorderMemos) return;
        var ordered = Memos.ToArray();
        var visibleIndex = 0;
        for (var i = 0; i < ordered.Length; i++)
            if (ordered[i].IsArchived == ShowArchived) ordered[i] = VisibleMemos[visibleIndex++];
        // Assign before moving: CollectionChanged refreshes the displayed views.
        for (var i = 0; i < ordered.Length; i++) ordered[i].Order = i;
        BatchChanges(() =>
        {
            for (var i = 0; i < ordered.Length; i++)
                if (Memos[i] != ordered[i]) Memos.Move(Memos.IndexOf(ordered[i]), i);
        });
        SaveRequested?.Invoke();
    }
    [RelayCommand]
    public void ClearArchived()
    {
        if (!Memos.Any(m => m.IsArchived)) return;
        ForgetUndo();
        BatchChanges(() =>
        {
            for (var i = Memos.Count - 1; i >= 0; i--)
                if (Memos[i].IsArchived) Memos.RemoveAt(i);
        });
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }
    private void BatchChanges(Action change)
    {
        _batchChanges = true;
        try { change(); }
        finally { _batchChanges = false; RefreshCollections(); }
    }

    public List<Memo> Snapshot() => Memos.Where(m => !m.IsEmptyNew).Select(m => m.Snapshot()).ToList();
}
