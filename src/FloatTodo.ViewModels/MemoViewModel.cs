using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatTodo.Core.Models;
using FloatTodo.Core.Services;

namespace FloatTodo.ViewModels;

public enum MemoViewMode { Preview, Editing }

public sealed partial class MemoViewModel : ObservableObject
{
    private readonly Memo _model;
    private readonly Action _contentChanged, _structureChanged;
    private readonly Action<MemoViewModel> _edit, _delete;
    internal bool IsNew { get; set; }
    public Guid Id => _model.Id;
    public int Order { get => _model.Order; internal set => _model.Order = value; }
    [ObservableProperty] private MemoViewMode viewMode;
    [ObservableProperty] private string timeText = "";
    [ObservableProperty] private string timeDescription = "";
    [ObservableProperty] private bool isOverdue;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeFontSize))]
    private double bodyFontSize = 14;

    public double TimeFontSize => Math.Max(10, BodyFontSize - 2);
    public (int Start, int Length) EditorSelection { get; set; }
    public bool IsEditing => ViewMode == MemoViewMode.Editing;
    public bool IsReadOnly => !IsEditing;
    public bool HasTime => _model.DueAt is not null || _model.DueDate is not null;
    [ObservableProperty] private bool isExpanded;
    public bool IsFocus => _model.IsFocus;
    public DateTimeOffset? ArchivedAt => _model.ArchivedAt;
    public DateTimeOffset? SnoozedUntil => _model.SnoozedUntil;
    public DateTimeOffset? ReminderAt => SnoozedUntil ?? Deadline;
    public DateTimeOffset? DueAt => _model.DueAt;
    public DateOnly? DueDate => _model.DueDate;
    public int? CountdownMinutes => _model.CountdownMinutes;
    public long? ReminderToken => _model.ReminderToken;
    public bool ReminderSent => _model.ReminderSent;
    public DateTimeOffset? Deadline => MemoSchedule.Deadline(_model);
    public string Text
    {
        get => _model.Text;
        set => SetText(value, fromEditor: false);
    }

    private void SetText(string value, bool fromEditor)
    {
        value = value.Replace("\r\n", "\n").Replace('\r', '\n');
        if (Text == value) return;
        var hadContent = HasContent;
        _model.Text = value;
        OnPropertyChanged(nameof(Text));
        if (!fromEditor) OnPropertyChanged(nameof(EditorText));
        if (hadContent != HasContent)
        {
            OnPropertyChanged(nameof(HasContent));
            ToggleArchiveCommand.NotifyCanExecuteChanged();
        }
        _contentChanged();
    }
    // A two-way TextBox binding must round-trip CR unchanged. Binding the LF
    // storage value back to the editor would replace its text and reset selection.
    public string EditorText
    {
        get => Text.Replace("\r\n", "\r").Replace('\n', '\r');
        set => SetText(value, fromEditor: true);
    }
    public bool IsArchived => _model.IsArchived;
    public event Action<MemoViewModel>? ArchiveChanging;
    public event Action<MemoViewModel>? TimeChanging;
    public event Action<MemoViewModel>? FocusRequested;
    public event Action<MemoViewModel>? Submitted;
    [RelayCommand] private void FocusTask() => FocusRequested?.Invoke(this);
    internal void SetFocus(bool value)
    {
        if (_model.IsFocus == value) return;
        _model.IsFocus = value;
        OnPropertyChanged(nameof(IsFocus));
    }

    public void SetArchived(bool archived) => ChangeArchive(archived, archived ? DateTimeOffset.Now : null);
    internal void ChangeArchive(bool archived, DateTimeOffset? timestamp)
    {
        if (IsArchived == archived) return;
        ArchiveChanging?.Invoke(this);
        _model.ArchivedAt = timestamp;
        _model.IsArchived = archived;
        // The legacy completion field remains in the file for older readers.
        _model.IsCompleted = archived;
        if (IsEditing) FinishEdit();
        OnPropertyChanged(nameof(IsArchived));
        OnPropertyChanged(nameof(ArchivedAt));
        ToggleArchiveCommand.NotifyCanExecuteChanged();
        RefreshTime(DateTimeOffset.UtcNow);
        _structureChanged();
    }
    public bool HasContent => !string.IsNullOrWhiteSpace(Text);
    private bool CanToggleArchive() => IsArchived || HasContent;
    [RelayCommand(CanExecute = nameof(CanToggleArchive))] private void ToggleArchive() => SetArchived(!IsArchived);
    public event Action? ReuseFeedbackRequested;
    public event Action? NextTaskRequested;
    public void RequestNextTask() => NextTaskRequested?.Invoke();
    public void TriggerReuseFeedback() => ReuseFeedbackRequested?.Invoke();
    public bool IsEmptyNew => IsNew && string.IsNullOrWhiteSpace(Text);

    public MemoViewModel(Memo model, Action contentChanged, Action structureChanged, Action<MemoViewModel> edit, Action<MemoViewModel> delete)
    {
        _model = model; _contentChanged = contentChanged; _structureChanged = structureChanged; _edit = edit; _delete = delete;
        _model.IsArchived = _model.IsCompleted = _model.IsArchived || _model.IsCompleted;
        RefreshTime(DateTimeOffset.UtcNow);
    }

    public MemoViewModel(Memo model, Action changed, Action<MemoViewModel> edit, Action<MemoViewModel> delete)
        : this(model, changed, changed, edit, delete) { }

    partial void OnViewModeChanged(MemoViewMode value)
    {
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsReadOnly));
    }
    [RelayCommand] private void BeginEdit() => _edit(this);
    [RelayCommand] private void Delete() => _delete(this);
    [RelayCommand] public void FinishEdit()
    {
        ViewMode = MemoViewMode.Preview;
        if (IsEmptyNew) _delete(this);
        else
        {
            IsNew = false;
            // Typing already requests a save. A scheduled note can also need a reminder refresh.
            if (HasTime) _structureChanged();
        }
    }

    [RelayCommand]
    public void SubmitEdit()
    {
        FinishEdit();
        Submitted?.Invoke(this);
    }

    public void SetCountdown(int minutes, DateTimeOffset now)
    {
        if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes));
        var due = now.AddMinutes(minutes);
        SetTime(due, null, minutes, now);
    }
    public void SetDeadline(DateTimeOffset instant, DateTimeOffset? now = null) => SetTime(instant, null, null, now ?? DateTimeOffset.UtcNow);
    public void SetDate(DateOnly date, DateTimeOffset? now = null)
    {
        if (date == DateOnly.MaxValue) throw new ArgumentOutOfRangeException(nameof(date));
        SetTime(null, date, null, now ?? DateTimeOffset.UtcNow);
    }
    public void ClearTime() => SetTime(null, null, null, DateTimeOffset.UtcNow);
    private void SetTime(DateTimeOffset? due, DateOnly? date, int? minutes, DateTimeOffset now)
    {
        TimeChanging?.Invoke(this);
        _model.SnoozedUntil = null;
        _model.ReminderToken = null;
        _model.DueAt = due; _model.DueDate = date; _model.CountdownMinutes = minutes; _model.ReminderSent = false;
        OnPropertyChanged(nameof(HasTime)); OnPropertyChanged(nameof(DueAt)); OnPropertyChanged(nameof(DueDate));
        OnPropertyChanged(nameof(CountdownMinutes)); OnPropertyChanged(nameof(ReminderSent)); OnPropertyChanged(nameof(Deadline));
        NotifyScheduleChanged(now);
    }

    internal void RestoreSchedule(Memo previous)
    {
        _model.DueAt = previous.DueAt;
        _model.DueDate = previous.DueDate;
        _model.CountdownMinutes = previous.CountdownMinutes;
        _model.ReminderToken = previous.ReminderToken;
        _model.SnoozedUntil = previous.SnoozedUntil;
        _model.ReminderSent = previous.ReminderSent;
        foreach (var name in new[] { nameof(HasTime), nameof(DueAt), nameof(DueDate), nameof(CountdownMinutes), nameof(ReminderSent), nameof(Deadline) })
            OnPropertyChanged(name);
        NotifyScheduleChanged(DateTimeOffset.UtcNow);
    }

    public bool SnoozeReminder(long token, DateTimeOffset now)
    {
        if (!MatchesReminder(token)) return false;
        _model.ReminderToken = null;
        _model.SnoozedUntil = now.AddMinutes(10);
        _model.ReminderSent = false;
        OnPropertyChanged(nameof(ReminderSent));
        NotifyScheduleChanged(now);
        return true;
    }

    public bool CompleteReminder(long token)
    {
        if (!MatchesReminder(token)) return false;
        _model.ReminderToken = null;
        SetArchived(true);
        return true;
    }

    public bool MatchesReminder(long token) => !IsArchived && ReminderSent && ReminderToken == token;

    private void NotifyScheduleChanged(DateTimeOffset now)
    {
        OnPropertyChanged(nameof(SnoozedUntil));
        OnPropertyChanged(nameof(ReminderAt));
        RefreshTime(now);
        _structureChanged();
    }

    // Claim before dispatching a notification; persisted state prevents repeat
    // reminders after hiding the panel, resuming from sleep, or restarting.
    public bool TryTakeReminder(DateTimeOffset now)
    {
        if (IsArchived || _model.ReminderSent || ReminderAt is not { } due || due > now || string.IsNullOrWhiteSpace(Text)) return false;
        _model.ReminderToken = Random.Shared.NextInt64(1, long.MaxValue);
        _model.ReminderSent = true;
        OnPropertyChanged(nameof(ReminderSent));
        _contentChanged();
        return true;
    }

    public void RefreshTime(DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";
        var due = MemoSchedule.Deadline(_model, zone);
        IsOverdue = !IsArchived && due is { } deadline && deadline <= now;
        if (due is null) { TimeText = ""; TimeDescription = ""; return; }
        TimeDescription = _model.DueDate is { } date
            ? (english ? $"{date:yyyy-MM-dd} (end of day)" : $"{date:yyyy-MM-dd} 当天结束前")
            : TimeZoneInfo.ConvertTime(due.Value, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
        if (IsArchived) { TimeText = (english ? "Due " : "原截止 ") + TimeDescription; return; }
        if (SnoozedUntil is { } snooze && !ReminderSent)
            TimeDescription += (english ? " · Reminder " : " · 提醒 ") + TimeZoneInfo.ConvertTime(snooze, zone).ToString("g");
        var remaining = due.Value - now;
        if (remaining <= TimeSpan.Zero)
        {
            TimeText = -remaining < TimeSpan.FromMinutes(1) ? (english ? "Due now" : "已到期")
                : (english ? "Overdue by " : "已逾期 ") + Duration(-remaining, english, roundUp: false);
            return;
        }
        if (_model.DueDate is { } day)
        {
            var days = day.DayNumber - DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).DayNumber;
            TimeText = days == 0 ? (english ? "Due today" : "今天到期")
                : days == 1 ? (english ? "Due tomorrow" : "明天到期")
                : (english ? $"{days} days left" : $"还有 {days} 天");
        }
        else TimeText = (english ? "Remaining: " : "还剩 ") + Duration(remaining, english);
    }

    private static string Duration(TimeSpan span, bool english, bool roundUp = true)
    {
        if (span < TimeSpan.FromMinutes(1)) return english ? "less than 1 min" : "不足 1 分钟";
        var minutes = (long)(roundUp ? Math.Ceiling(span.TotalMinutes) : Math.Floor(span.TotalMinutes));
        var days = minutes / 1440;
        var hours = minutes % 1440 / 60;
        var rest = minutes % 60;
        if (days > 0 && hours == 0) return english ? $"{days}d" : $"{days} 天";
        if (days > 0) return english ? $"{days}d {hours}h" : $"{days} 天 {hours} 小时";
        if (hours > 0 && rest == 0) return english ? $"{hours}h" : $"{hours} 小时";
        if (hours > 0) return english ? $"{hours}h {rest}m" : $"{hours} 小时 {rest} 分钟";
        return english ? $"{minutes} min" : $"{minutes} 分钟";
    }

    public Memo Snapshot() => new()
    {
        Id = Id, CreatedAt = _model.CreatedAt, Order = Order, Text = Text, IsCompleted = IsArchived, IsArchived = IsArchived,
        DueAt = DueAt, DueDate = DueDate, CountdownMinutes = CountdownMinutes, ReminderSent = ReminderSent,
        ArchivedAt = ArchivedAt, SnoozedUntil = SnoozedUntil, IsFocus = IsFocus, ReminderToken = ReminderToken
    };
}
