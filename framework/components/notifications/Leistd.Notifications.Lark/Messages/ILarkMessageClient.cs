using Leistd.Notifications.Chats;

namespace Leistd.Notifications.Lark.Messages;

/// <summary>向 Lark（国际站）发送卡片消息。凭据每次传入，可同时服务多个应用。</summary>
/// <remarks>
/// <para>没有确认送达时抛 <see cref="ChatDeliveryException"/>，按 <see cref="ChatDeliveryException.Failure"/> 决定能否重发；本客户端不重试。</para>
/// <para>单次请求最长 30 秒；要更短的期限时取消 <c>ct</c>，此时抛 <see cref="OperationCanceledException"/>，消息是否送达未知。</para>
/// </remarks>
public interface ILarkMessageClient
{
    /// <summary>机器人按工作邮箱给个人发消息，返回消息编号；收件人须在应用的可用范围内。</summary>
    /// <param name="app">应用凭据。</param>
    /// <param name="email">收件人的工作邮箱。</param>
    /// <param name="message">消息。</param>
    /// <param name="idempotencyKey">防重标识，最长 50 个字符；相同标识一小时内至多成功一次，发往不同收件人时须不同。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string> SendToUserAsync(LarkAppCredentials app, string email, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default);

    /// <summary>机器人给所在的群发消息，返回消息编号。</summary>
    /// <param name="app">应用凭据。</param>
    /// <param name="chatId">群编号，见 <see cref="ListChatsAsync"/>。</param>
    /// <param name="message">消息。</param>
    /// <param name="idempotencyKey">防重标识，最长 50 个字符；相同标识一小时内至多成功一次，发往不同群时须不同。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string> SendToChatAsync(LarkAppCredentials app, string chatId, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default);

    /// <summary>经群自定义机器人的 Webhook 发消息；没有防重机制，结果未知时重发可能重复。</summary>
    /// <param name="webhookUrl">Webhook 地址，本身就是凭据。</param>
    /// <param name="signingSecret">签名密钥；群机器人没有启用签名校验时为 <see langword="null"/>。</param>
    /// <param name="message">消息。</param>
    /// <param name="ct">取消令牌。</param>
    Task SendToWebhookAsync(string webhookUrl, string? signingSecret, ChatMessage message, CancellationToken ct = default);

    /// <summary>列出机器人所在的全部群，不含单聊。</summary>
    /// <param name="app">应用凭据。</param>
    /// <param name="ct">取消令牌。</param>
    Task<IReadOnlyList<LarkChat>> ListChatsAsync(LarkAppCredentials app, CancellationToken ct = default);
}
