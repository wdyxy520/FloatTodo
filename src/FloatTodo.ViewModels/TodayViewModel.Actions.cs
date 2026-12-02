using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatTodo.Core.Models;

namespace FloatTodo.ViewModels;

public enum UndoOperation { None, Archive, Restore, Delete, Schedule, Split }

public sealed partial class TodayViewModel
{
    private Action? _undo;
    private HashSet<MemoViewModel>? _undoBatch;
    private bool _undoing;
    [ObservableProperty] private UndoOperation lastOperation;
    [ObservableProperty] private bool savedToDisk;
    [ObservableProperty] private bool shortcutUnavailable;
    [ObservableProperty] private string query = "";
    [ObservableProperty] private bool searchBoth;
    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);
    public event Action<MemoViewModel>? EditorSubmitted;
    public event Action<MemoViewModel, MemoViewModel>? ContinuedEditing;

    partial void OnQueryChanged(string value) => SearchChanged();
    partial void OnSearchBothChanged(bool value) => SearchChanged();
    private void SearchChanged()
    {
        OnPropertyChanged(nameof(CanReorderMemos));
        RefreshCollections();
    }

    private static IEnumerable<MemoViewModel> NextTasks(IEnumerable<MemoViewModel> active)
    {
        var focused = active.FirstOrDefault(m => m.IsFocus);
        if (focused is not null) yield return focused;
        var candidates = active.Where(m => m != focused && m.HasTime).OrderBy(m => m.Deadline).Take(2).ToArray();
        foreach (var task in candidates) yield return task;
        if (focused is null && candidates.Length == 0 && active.FirstOrDefault() is { } first) yield return first;
    }

    private void ToggleFocus(MemoViewModel task)
    {
        if (task.IsArchived || !task.HasContent) return;
        if (_undoBatch?.Contains(task) == true) ForgetUndo();
        var select = !task.IsFocus;
        foreach (var memo in Memos.Where(m => m.IsFocus)) memo.SetFocus(false);
        task.SetFocus(select);
        RefreshCollections();
        SaveRequested?.Invoke();
    }

    private void Remember(UndoOperation kind, Action undo)
    {
        if (_undoing || _batchChanges) return;
        _undo = undo;
        _undoBatch = null;
        if (LastOperation == kind) OnPropertyChanged(nameof(LastOperation));
        else LastOperation = kind;
        UndoCommand.NotifyCanExecuteChanged();
    }

    private void ForgetUndo()
    {
        _undo = null;
        _undoBatch = null;
        LastOperation = UndoOperation.None;
        UndoCommand.NotifyCanExecuteChanged();
    }

    private bool CanUndo() => _undo is not null;
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undo is not { } action) return;
        ForgetUndo();
        _undoing = true;
        try { BatchChanges(action); }
        finally { _undoing = false; }
        NotifyEditing();
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
    }

    public static string[] PasteLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n')
        .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public bool SplitPaste(MemoViewModel source, string expected, int start, int length)
    {
        if (!Memos.Contains(source) || source.IsArchived || source.Text != expected || start < 0 || length < 1 || start > expected.Length - length) return false;
        var lines = PasteLines(expected.Substring(start, length));
        if (lines.Length < 2) return false;
        var remaining = expected.Remove(start, length);
        var reuseFirst = string.IsNullOrWhiteSpace(remaining);
        var added = new List<MemoViewModel>();
        BatchChanges(() =>
        {
            source.Text = reuseFirst ? lines[0] : remaining;
            source.FinishEdit();
            var index = Memos.IndexOf(source) + 1;
            foreach (var line in lines.Skip(reuseFirst ? 1 : 0))
            {
                var item = Wrap(new Memo { Text = line });
                Memos.Insert(index++, item);
                added.Add(item);
            }
            Reindex();
        });
        Remember(UndoOperation.Split, () =>
        {
            foreach (var item in added) Memos.Remove(item);
            source.Text = expected;
            Reindex();
        });
        _undoBatch = added.Append(source).ToHashSet();
        SaveRequested?.Invoke();
        return true;
    }

    public int MergeBackup(IEnumerable<Memo> imported)
    {
        var ids = Memos.Select(m => m.Id).ToHashSet();
        var newItems = imported.Where(m => ids.Add(m.Id)).OrderBy(m => m.Order).ToArray();
        if (newItems.Length == 0) return 0;
        ForgetUndo();
        var focused = Memos.Any(m => m.IsFocus);
        BatchChanges(() =>
        {
            foreach (var model in newItems)
            {
                var vm = Wrap(model);
                if (focused) vm.SetFocus(false);
                focused |= vm.IsFocus;
                Memos.Add(vm);
            }
            Reindex();
        });
        ScheduleRefreshRequested?.Invoke();
        SaveRequested?.Invoke();
        return newItems.Length;
    }

    private void Reindex()
    {
        for (var i = 0; i < Memos.Count; i++) Memos[i].Order = i;
    }
}
