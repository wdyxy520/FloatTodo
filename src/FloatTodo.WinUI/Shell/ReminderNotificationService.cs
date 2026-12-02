using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace FloatTodo.WinUI.Shell;

internal sealed class ReminderNotificationService : IDisposable
{
    private readonly Action<Guid, string, long> _open;
    private bool _registered;

    public ReminderNotificationService(Action<Guid, string, long> open)
    {
        _open = open;
        try
        {
            AppNotificationManager.Default.NotificationInvoked += OnInvoked;
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
            System.Diagnostics.Debug.WriteLine($"[Reminders] Notification registration failed: {ex}");
        }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var data = args.Arguments;
        if (!data.TryGetValue("task", out var key) || !Guid.TryParse(key, out var id)) return;
        data.TryGetValue("action", out var action);
        data.TryGetValue("token", out var token);
        long.TryParse(token, out var ticks);
        _open(id, action ?? "open", ticks);
    }

    public bool TryShow(Guid id, string text, long token)
    {
        if (!_registered) return false;
        try
        {
            AppNotificationButton Button(string label, string action) => new AppNotificationButton(Loc.Get(label))
                .AddArgument("task", id.ToString()).AddArgument("action", action).AddArgument("token", token.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var notification = new AppNotificationBuilder()
                .AddArgument("task", id.ToString())
                .AddText(Loc.Get("TaskReminderTitle"))
                .AddText(text.Length > 240 ? text[..240] + "…" : text)
                .AddButton(Button("TaskCompleteArchive", "complete"))
                .AddButton(Button("SnoozeTen", "snooze"))
                .BuildNotification();
            notification.Tag = id.ToString("N");
            AppNotificationManager.Default.Show(notification);
            return notification.Id != 0;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Reminders] Notification failed: {ex}");
            return false;
        }
    }

    public void Dispose()
    {
        if (!_registered) return;
        AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
        try { AppNotificationManager.Default.Unregister(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Reminders] Unregister failed: {ex}"); }
        _registered = false;
    }
}
