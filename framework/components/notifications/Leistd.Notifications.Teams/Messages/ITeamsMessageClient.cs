using Leistd.Notifications.Chats;

namespace Leistd.Notifications.Teams.Messages;

/// <summary>向 Teams 发送卡片消息。凭据每次传入，可同时服务多个机器人。</summary>
/// <remarks>
/// <para>没有确认送达时抛 <see cref="ChatDeliveryException"/>，按 <see cref="ChatDeliveryException.Failure"/> 决定能否重发；本客户端不重试。
/// Teams 没有防重机制，结果未知时重发可能重复。</para>
/// <para>单次请求最长 30 秒；要更短的期限时取消 <c>ct</c>，此时抛 <see cref="OperationCanceledException"/>，消息是否送达未知。</para>
/// </remarks>
public interface ITeamsMessageClient
{
    /// <summary>机器人给个人发消息，返回消息编号；应用须已安装给本人，否则被拒绝。</summary>
    /// <param name="bot">机器人凭据。</param>
    /// <param name="userObjectId">收件人在该租户的 Microsoft Entra 对象标识（oid）；不接受邮箱。</param>
    /// <param name="message">消息。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string> SendToUserAsync(TeamsBotCredentials bot, string userObjectId, ChatMessage message, CancellationToken ct = default);

    /// <summary>机器人给已安装应用的频道、群聊或单聊发消息，返回消息编号；发到频道时新开一个帖子。</summary>
    /// <param name="bot">机器人凭据。</param>
    /// <param name="conversationId">会话编号，来自安装事件（<c>TeamsInstallation.ConversationId</c>）。</param>
    /// <param name="serviceUrl">会话的服务地址，来自安装事件；为 <see langword="null"/> 时用公有云的全局地址。</param>
    /// <param name="message">消息。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string> SendToConversationAsync(TeamsBotCredentials bot, string conversationId, string? serviceUrl, ChatMessage message, CancellationToken ct = default);

    /// <summary>经 Teams Workflows 的 Webhook 发消息。</summary>
    /// <remarks>成功只表示工作流已受理；工作流内部发帖失败时这里得不到结果，须在 Power Automate 的运行历史里查看。</remarks>
    /// <param name="webhookUrl">Webhook 地址，本身就是凭据。</param>
    /// <param name="message">消息。</param>
    /// <param name="ct">取消令牌。</param>
    Task SendToWebhookAsync(string webhookUrl, ChatMessage message, CancellationToken ct = default);
}
