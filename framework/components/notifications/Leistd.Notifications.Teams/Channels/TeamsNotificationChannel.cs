using Leistd.BackgroundJobs.Queues;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Teams.Messages;
using Leistd.Notifications.Teams.Options;
using Leistd.Notifications.Recipients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Teams.Channels;

/// <summary>通知的 Teams 渠道：机器人发给个人，机器人或 Workflows Webhook 发到频道与群聊，经后台队列异步发送。</summary>
/// <remarks>
/// <para>群地址以 <c>https://</c> 开头时按 Workflows Webhook 发送，否则作为会话编号由机器人经公有云的全局地址发送。</para>
/// <para>发到群的只有标题与按钮，不带正文：群里的人不一定有权看详情。</para>
/// <para>队列满时丢弃这一条并记警告，不阻塞发布方；发送失败由队列记日志，不重试。</para>
/// </remarks>
/// <param name="recipients">收件地址解析。</param>
/// <param name="queue">后台任务队列。</param>
/// <param name="options">渠道选项。</param>
/// <param name="logger">日志。</param>
public sealed class TeamsNotificationChannel(
    INotificationRecipientResolver recipients,
    IBackgroundTaskQueue queue,
    IOptions<TeamsNotificationOptions> options,
    ILogger<TeamsNotificationChannel> logger) : INotificationChannel, INotificationChatChannel
{
    /// <summary>渠道名，也是通知偏好设置名里的渠道段。</summary>
    public const string ChannelName = "Teams";

    /// <inheritdoc cref="INotificationChannel.Name" />
    public string Name => ChannelName;

    /// <inheritdoc />
    public async Task DeliverAsync(string userId, NotificationOutputDto notification, CancellationToken ct = default)
    {
        if (GetCredentials() is not { } bot || await recipients.ResolveAsync(userId, ChannelName, ct) is not { Length: > 0 } objectId)
        {
            return;
        }

        var message = CreateMessage(notification, notification.Content);
        Enqueue(notification.Id, (client, token) => client.SendToUserAsync(bot, objectId, message, token));
    }

    /// <inheritdoc />
    public Task DeliverToChatAsync(string address, NotificationOutputDto notification, CancellationToken ct = default)
    {
        var message = CreateMessage(notification, text: null);
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Enqueue(notification.Id, (client, token) => client.SendToWebhookAsync(address, message, token));
            return Task.CompletedTask;
        }

        var bot = GetCredentials()
            ?? throw new InvalidOperationException("Delivering to a Teams conversation id requires the AppId, AppSecret and TenantId of the Teams notification channel.");
        Enqueue(notification.Id, (client, token) => client.SendToConversationAsync(bot, address, serviceUrl: null, message, token));
        return Task.CompletedTask;
    }

    private TeamsBotCredentials? GetCredentials()
        => options.Value is { AppId: { Length: > 0 } appId, AppSecret: { Length: > 0 } appSecret, TenantId: { Length: > 0 } tenantId }
            ? new TeamsBotCredentials(appId, appSecret, tenantId)
            : null;

    private ChatMessage CreateMessage(NotificationOutputDto notification, string? text) => new(
        notification.Title,
        text,
        NotificationLinks.Resolve(notification.Link, options.Value.PublicBaseUrl),
        options.Value.LinkText,
        notification.Urgency);

    private void Enqueue(string notificationId, Func<ITeamsMessageClient, CancellationToken, Task> send)
    {
        if (!queue.TryQueue((services, token) => new ValueTask(send(services.GetRequiredService<ITeamsMessageClient>(), token))))
        {
            logger.LogWarning("The background queue is full; notification {NotificationId} was not sent to Teams.", notificationId);
        }
    }
}
