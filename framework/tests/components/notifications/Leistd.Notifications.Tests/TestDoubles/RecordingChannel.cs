using Leistd.Notifications.Channels;
using Leistd.Notifications.Dtos;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>记下投递过的通知，默认是站内渠道。</summary>
internal sealed class RecordingChannel(string name = INotificationChannel.InAppName) : INotificationChannel
{
    public string Name => name;

    // 连通知一起记：推送里的 ID 必须与落库的那条一致，只记 userId 验不到这件事。
    public List<(string UserId, NotificationOutputDto Notification)> ToUser { get; } = [];

    public Task DeliverAsync(string userId, NotificationOutputDto notification, CancellationToken ct = default)
    {
        ToUser.Add((userId, notification));
        return Task.CompletedTask;
    }
}
