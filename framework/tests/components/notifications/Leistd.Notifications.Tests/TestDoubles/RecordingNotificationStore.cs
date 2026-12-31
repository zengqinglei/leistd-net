using Leistd.Data.Paging;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Stores;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>记下保存过的通知；收件人属于 <see cref="FailingUserIds"/> 时保存失败。</summary>
internal sealed class RecordingNotificationStore : INotificationStore
{
    public List<(NotificationOutputDto Notification, string UserId)> Saved { get; } = [];

    public HashSet<string> FailingUserIds { get; } = [];

    public Task SaveAsync(NotificationOutputDto notification, string userId, CancellationToken ct = default)
    {
        if (FailingUserIds.Contains(userId))
        {
            throw new InvalidOperationException("The store is unavailable.");
        }

        Saved.Add((notification, userId));
        return Task.CompletedTask;
    }

    public Task<PagedResult<NotificationOutputDto>> GetByUserAsync(
        string userId, PageRequest page, bool unreadOnly = false, CancellationToken ct = default)
        => Task.FromResult(PagedResult<NotificationOutputDto>.Empty);

    public Task<bool> DeleteAsync(string notificationId, string userId, CancellationToken ct = default) => Task.FromResult(false);

    public Task<int> DeleteAllAsync(string userId, CancellationToken ct = default) => Task.FromResult(0);

    public Task MarkAsReadAsync(string notificationId, string userId, CancellationToken ct = default) => Task.CompletedTask;

    public Task MarkAllAsReadAsync(string userId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<int> GetUnreadCountAsync(string userId, CancellationToken ct = default) => Task.FromResult(0);
}
