using System.Collections.Concurrent;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace LiveIsland.Probe;

public enum NotificationAccessState
{
    Allowed,
    Denied,
    Unavailable
}

public enum NotificationPriority
{
    Passive = 0,
    Normal = 1,
    Attention = 2,
    Urgent = 3
}

public sealed record NotificationPayload(
    string AppName,
    string Title,
    string Body,
    DateTimeOffset CreatedAt,
    string? AppUserModelId,
    AgentTaskState? AgentState = null,
    string? ReturnCommand = null);

public sealed class NotificationListenerService : IDisposable
{
    private readonly ConcurrentDictionary<string, byte> _seen = new();
    private UserNotificationListener? _listener;
    private bool _disposed;

    public event EventHandler<NotificationPayload>? NotificationReceived;

    public string LastDiagnostic { get; private set; } = "Not started";

    public async Task<NotificationAccessState> StartAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var accessStatus = await _listener.RequestAccessAsync();
            LastDiagnostic = $"Access status: {accessStatus}";
            if (accessStatus != UserNotificationListenerAccessStatus.Allowed)
            {
                return accessStatus == UserNotificationListenerAccessStatus.Denied
                    ? NotificationAccessState.Denied
                    : NotificationAccessState.Unavailable;
            }

            var baseline = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            foreach (var notification in baseline)
            {
                _seen.TryAdd(GetIdentity(notification), 0);
            }

            _listener.NotificationChanged += Listener_NotificationChanged;
            LastDiagnostic = $"Access status: {accessStatus}; listener subscribed";
            return NotificationAccessState.Allowed;
        }
        catch (Exception exception)
        {
            LastDiagnostic = $"{exception.GetType().FullName}; HRESULT=0x{exception.HResult:X8}; {exception.Message}";
            return NotificationAccessState.Unavailable;
        }
    }

    private async void Listener_NotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        if (_disposed || args.ChangeKind != UserNotificationChangedKind.Added)
        {
            return;
        }

        try
        {
            var notifications = await sender.GetNotificationsAsync(NotificationKinds.Toast);
            foreach (var notification in notifications.OrderBy(item => item.CreationTime))
            {
                if (!_seen.TryAdd(GetIdentity(notification), 0))
                {
                    continue;
                }

                var payload = Extract(notification);
                if (payload is not null)
                {
                    NotificationReceived?.Invoke(this, payload);
                }
            }
        }
        catch
        {
            // A malformed notification must not stop later notifications.
        }
    }

    private static string GetIdentity(UserNotification notification) =>
        $"{notification.Id}:{notification.CreationTime.UtcTicks}";

    private static NotificationPayload? Extract(UserNotification notification)
    {
        try
        {
            var binding = notification.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding is null)
            {
                return null;
            }

            var text = binding.GetTextElements()
                .Select(element => element.Text?.Trim() ?? string.Empty)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToList();

            if (text.Count == 0)
            {
                return null;
            }

            var appName = notification.AppInfo.DisplayInfo.DisplayName;
            var title = text[0];
            var body = text.Count > 1 ? string.Join(Environment.NewLine, text.Skip(1)) : string.Empty;

            return new NotificationPayload(
                string.IsNullOrWhiteSpace(appName) ? "未知应用" : appName,
                title,
                body,
                notification.CreationTime,
                notification.AppInfo.AppUserModelId);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_listener is not null)
        {
            _listener.NotificationChanged -= Listener_NotificationChanged;
        }
    }
}
