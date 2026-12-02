using FloatTodo.ViewModels;
using Microsoft.UI.Dispatching;

namespace FloatTodo.WinUI.Services;

internal sealed class TaskReminderCoordinator : IDisposable
{
    private readonly TodayViewModel _tasks;
    private readonly DispatcherQueueTimer _timer;
    private readonly Action<MemoViewModel> _notify;
    private bool _updating, _disposed;

    public TaskReminderCoordinator(TodayViewModel tasks, DispatcherQueue dispatcher, Action<MemoViewModel> notify)
    {
        _tasks = tasks; _notify = notify;
        _timer = dispatcher.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Refresh();
        _tasks.ScheduleRefreshRequested += Refresh;
        dispatcher.TryEnqueue(Refresh);
    }

    private void Refresh()
    {
        if (_disposed || _updating) return;
        _updating = true;
        _timer.Stop();
        try
        {
            var now = DateTimeOffset.UtcNow;
            TimeSpan? next = null;
            foreach (var task in _tasks.Memos.ToArray())
            {
                task.RefreshTime(now);
                if (task.TryTakeReminder(now)) _notify(task);
                if (task.IsArchived || task.Deadline is not { } due) continue;
                var nextTick = !task.ReminderSent && task.ReminderAt is { } wake && wake > now ? wake : due;
                var interval = nextTick > now ? nextTick - now : TimeSpan.FromMinutes(1);
                if (interval > TimeSpan.FromMinutes(1)) interval = TimeSpan.FromMinutes(1);
                if (interval < TimeSpan.FromMilliseconds(100)) interval = TimeSpan.FromMilliseconds(100);
                if (next is null || interval < next) next = interval;
            }
            if (next is { } delay) { _timer.Interval = delay; _timer.Start(); }
        }
        finally { _updating = false; }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _tasks.ScheduleRefreshRequested -= Refresh;
    }
}
