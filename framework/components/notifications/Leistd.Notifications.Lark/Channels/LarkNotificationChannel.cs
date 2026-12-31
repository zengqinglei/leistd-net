using Leistd.BackgroundJobs.Queues;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Lark.Messages;
using Leistd.Notifications.Lark.Options;
using Leistd.Notifications.Recipients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Lark.Channels;

/// <summary>通知的 Lark 渠道：应用机器人发给个人，机器人或 Webhook 发到群，经后台队列异步发送。</summary>
/// <remarks>
/// <para>群地址以 <c>https://</c> 开头时按群自定义机器人的 Webhook 发送，否则作为群编号由应用机器人发送。</para>
/// <para>发到群的只有标题与按钮，不带正文：群里的人不一定有权看详情。</para>
/// <para>队列满时丢弃这一条并记警告，不阻塞发布方；发送失败由队列记日志，不重试。</para>
/// </remarks>
/// <param name="recipients">收件地址解析。</param>
/// <param name="queue">后台任务队列。</param>
/// <param name="options">渠道选项。</param>
/// <param name="logger">日志。</param>
public sealed class LarkNotificationChannel(
    INotificationRecipientResolver recipients,
    IBackgroundTaskQueue queue,
    IOptions<LarkNotificationOptions> options,
    ILogger<LarkNotificationChannel> logger) : INotificationChannel, INotificationChatChannel
{
    /// <summary>渠道名，也是通知偏好设置名里的渠道段。</summary>
    public const string ChannelName = "Lark";

    /// <inheritdoc cref="INotificationChannel.Name" />
    public string Name => ChannelName;

    /// <inheritdoc />
    public async Task DeliverAsync(string userId, NotificationOutputDto notification, CancellationToken ct = default)
    {
        if (GetCredentials() is not { } app || await recipients.ResolveAsync(userId, ChannelName, ct) is not { Length: > 0 } email)
        {
            return;
        }

        var message = CreateMessage(notification, notification.Content);
        Enqueue(notification.Id, (client, token) => client.SendToUserAsync(app, email, message, notification.Id, token));
    }

    /// <inheritdoc />
    public Task DeliverToChatAsync(string address, NotificationOutputDto notification, CancellationToken ct = default)
    {
        var message = CreateMessage(notification, text: null);
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var signingSecret = options.Value.WebhookSigningSecret;
            Enqueue(notification.Id, (client, token) => client.SendToWebhookAsync(address, signingSecret, message, token));
            return Task.CompletedTask;
        }

        var app = GetCredentials()
            ?? throw new InvalidOperationException("Delivering to a Lark chat id requires the AppId and AppSecret of the Lark notification channel.");
        Enqueue(notification.Id, (client, token) => client.SendToChatAsync(app, address, message, notification.Id, token));
        return Task.CompletedTask;
    }

    private LarkAppCredentials? GetCredentials()
        => options.Value is { AppId: { Length: > 0 } appId, AppSecret: { Length: > 0 } appSecret }
            ? new LarkAppCredentials(appId, appSecret)
            : null;

    private ChatMessage CreateMessage(NotificationOutputDto notification, string? text) => new(
        notification.Title,
        text,
        NotificationLinks.Resolve(notification.Link, options.Value.PublicBaseUrl),
        options.Value.LinkText,
        notification.Urgency);

    private void Enqueue(string notificationId, Func<ILarkMessageClient, CancellationToken, Task> send)
    {
        if (!queue.TryQueue((services, token) => new ValueTask(send(services.GetRequiredService<ILarkMessageClient>(), token))))
        {
            logger.LogWarning("The background queue is full; notification {NotificationId} was not sent to Lark.", notificationId);
        }
    }
}
