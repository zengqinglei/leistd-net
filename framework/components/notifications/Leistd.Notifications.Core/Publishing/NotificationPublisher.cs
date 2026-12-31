using Leistd.Timing;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Stores;
using Leistd.Notifications.Filters;
using Leistd.Notifications.Groups;
using Leistd.Notifications.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Publishing;

/// <summary>为收件人创建并持久化通知记录，再交各渠道投递。</summary>
/// <remarks>
/// 必须注册一个权威存储；可注册多个投递渠道。存储失败终止发布，渠道失败相互隔离。
/// 每个渠道投不投由 <see cref="INotificationDeliveryFilter"/> 决定，站内渠道同时决定是否落库。
/// </remarks>
public class NotificationPublisher(
    IClock clock,
    IEnumerable<INotificationChannel> channels,
    INotificationStore store,
    INotificationDeliveryFilter filter,
    IOptions<NotificationOptions> options,
    ILogger<NotificationPublisher> logger,
    INotificationGroupResolver? groupResolver = null) : INotificationPublisher
{
    /// <inheritdoc />
    public async Task PublishToUserAsync(string userId, NotificationInputDto notification, CancellationToken ct = default)
    {
        var userNotification = CreateOutput(notification);

        // 站内是历史与实时推送共同的开关：不投站内，就既不落库也不推送
        var inApp = await filter.ShouldDeliverAsync(userId, userNotification, INotificationChannel.InAppName, ct);

        // 先保存，再投递同一记录，确保客户端可用推送中的 ID 查询或标记已读。
        if (inApp)
        {
            await store.SaveAsync(userNotification, userId, ct);
        }

        // 隔离渠道故障，但不吞掉调用方的取消。
        foreach (var channel in channels)
        {
            var allowed = channel.Name == INotificationChannel.InAppName
                ? inApp
                : await filter.ShouldDeliverAsync(userId, userNotification, channel.Name, ct);
            if (!allowed)
            {
                continue;
            }

            try
            {
                await channel.DeliverAsync(userId, userNotification, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Notification channel {Channel} failed to deliver notification {NotificationId} to user {UserId}; remaining channels continue",
                    channel.GetType().Name,
                    userNotification.Id,
                    userId);
            }
        }
    }

    /// <inheritdoc />
    public async Task PublishToGroupAsync(
        string groupKey,
        Func<string?, CancellationToken, Task<NotificationInputDto>> render,
        NotificationGroupTargets targets = NotificationGroupTargets.All,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupKey);
        ArgumentNullException.ThrowIfNull(render);
        if (groupResolver is null)
        {
            throw new InvalidOperationException(
                $"Publishing to a group requires an {nameof(INotificationGroupResolver)}; register one in the host.");
        }

        var group = await groupResolver.ResolveAsync(groupKey, ct);
        if (targets.HasFlag(NotificationGroupTargets.Members))
        {
            foreach (var userId in group.MemberUserIds.Distinct(StringComparer.Ordinal))
            {
                await PublishToMemberAsync(groupKey, userId, render, ct);
            }
        }

        if (targets.HasFlag(NotificationGroupTargets.Chats) && group.Chats.Count > 0)
        {
            await PublishToChatsAsync(groupKey, group.Chats, render, ct);
        }
    }

    private async Task PublishToMemberAsync(
        string groupKey,
        string userId,
        Func<string?, CancellationToken, Task<NotificationInputDto>> render,
        CancellationToken ct)
    {
        try
        {
            await PublishToUserAsync(userId, await render(userId, ct), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(
                ex,
                "Failed to publish a notification to member {UserId} of group {GroupKey}; remaining targets continue",
                userId,
                groupKey);
        }
    }

    private async Task PublishToChatsAsync(
        string groupKey,
        IReadOnlyCollection<NotificationChat> chats,
        Func<string?, CancellationToken, Task<NotificationInputDto>> render,
        CancellationToken ct)
    {
        NotificationInputDto content;
        try
        {
            content = await render(null, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Failed to render the chat notification of group {GroupKey}; none of its chats receive it", groupKey);
            return;
        }

        foreach (var chat in chats.Distinct())
        {
            // 每个群一个标识：渠道拿它防重时，同一内容发往不同群不会互相吞掉
            var notification = CreateOutput(content);
            try
            {
                var channel = channels.OfType<INotificationChatChannel>().FirstOrDefault(candidate => candidate.Name == chat.Channel)
                    ?? throw new InvalidOperationException($"No registered notification channel named '{chat.Channel}' can deliver to chats.");
                await channel.DeliverToChatAsync(chat.Address, notification, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // 群地址可能是带密钥的 Webhook，不写日志
                logger.LogError(
                    ex,
                    "Notification channel {Channel} failed to deliver notification {NotificationId} to a chat of group {GroupKey}; remaining chats continue",
                    chat.Channel,
                    notification.Id,
                    groupKey);
            }
        }
    }

    // 每次发布创建独立记录，同一内容扇出时不共享主键
    private NotificationOutputDto CreateOutput(NotificationInputDto notification) => new()
    {
        Id = Guid.CreateVersion7().ToString("N"),
        Title = notification.Title,
        Content = notification.Content,
        Type = notification.Type,
        Urgency = options.Value.UrgencyOf(notification.Type),
        Link = notification.Link,
        Icon = notification.Icon,
        IsRead = false,
        CreationTime = clock.Now,
        RelatedEntityId = notification.RelatedEntityId,
        RelatedEntityType = notification.RelatedEntityType,
        Metadata = notification.Metadata
    };
}
