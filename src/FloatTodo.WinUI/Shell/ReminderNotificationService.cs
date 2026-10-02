using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace FloatTodo.WinUI.Shell;

internal sealed class ReminderNotificationService : IDisposable
{
    private readonly Action _open;
    private bool _registered;

    public ReminderNotificationService(Action open)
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

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) => _open();

    public bool TryShow(Guid id, string text)
    {
        if (!_registered) return false;
        try
        {
            var notification = new AppNotificationBuilder()
                .AddArgument("task", id.ToString())
                .AddText(Loc.Get("TaskReminderTitle"))
                .AddText(text.Length > 240 ? text[..240] + "…" : text)
                .BuildNotification();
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
