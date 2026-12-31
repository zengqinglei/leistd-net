using System.Text.Json;
using Leistd.Notifications.Chats;
using Microsoft.Extensions.Caching.Memory;

namespace Leistd.Notifications.Teams.Messages;

internal sealed class TeamsMessageClient(IHttpClientFactory httpClientFactory, IMemoryCache cache) : ITeamsMessageClient
{
    internal const string HttpClientName = "Leistd.Notifications.Teams";

    // 公有云的全局服务地址：没有来自安装事件的地址时，官方文档要求用它主动发消息
    private const string GlobalServiceUrl = "https://smba.trafficmanager.net/teams";

    // 令牌到期前提前换新
    private const int TokenRefreshMarginSeconds = 300;

    /// <inheritdoc />
    public async Task<string> SendToUserAsync(TeamsBotCredentials bot, string userObjectId, ChatMessage message, CancellationToken ct = default)
    {
        // 同一机器人与同一个人始终得到同一个会话，重复创建没有副作用
        var conversation = await SendAuthorizedAsync(
            bot,
            $"{GlobalServiceUrl}/v3/conversations",
            new
            {
                bot = new { id = $"28:{bot.AppId}" },
                members = new[] { new { id = userObjectId } },
                channelData = new { tenant = new { id = bot.TenantId } }
            },
            ChatDeliveryFailure.Retryable,
            ct);
        return await SendToConversationAsync(bot, conversation.GetProperty("id").GetString()!, serviceUrl: null, message, ct);
    }

    /// <inheritdoc />
    public async Task<string> SendToConversationAsync(
        TeamsBotCredentials bot,
        string conversationId,
        string? serviceUrl,
        ChatMessage message,
        CancellationToken ct = default)
    {
        var activity = await SendAuthorizedAsync(
            bot,
            $"{(serviceUrl ?? GlobalServiceUrl).TrimEnd('/')}/v3/conversations/{Uri.EscapeDataString(conversationId)}/activities",
            // summary 是系统通知与活动列表里的预览文字，只有卡片时不带它就看不到标题
            new { type = "message", summary = message.Title, attachments = new[] { TeamsCard.CreateAttachment(message) } },
            ChatDeliveryFailure.Unknown,
            ct);
        return activity.GetProperty("id").GetString()!;
    }

    /// <inheritdoc />
    public async Task SendToWebhookAsync(string webhookUrl, ChatMessage message, CancellationToken ct = default)
    {
        using var request = ChatHttp.CreateRequest(
            HttpMethod.Post,
            webhookUrl,
            new { type = "message", attachments = new[] { TeamsCard.CreateAttachment(message) } });
        await SendAsync(request, ChatDeliveryFailure.Unknown, ct);
    }

    private async Task<JsonElement> SendAuthorizedAsync(
        TeamsBotCredentials bot,
        string url,
        object body,
        ChatDeliveryFailure interrupted,
        CancellationToken ct)
    {
        using var request = ChatHttp.CreateRequest(HttpMethod.Post, url, body, await GetAccessTokenAsync(bot, ct));
        return await SendAsync(request, interrupted, ct);
    }

    // 以整份凭据为缓存键：换了密钥就重新取令牌，不会拿旧令牌掩盖错误的新密钥
    private async Task<string> GetAccessTokenAsync(TeamsBotCredentials bot, CancellationToken ct)
    {
        if (cache.TryGetValue(bot, out string? cached))
        {
            return cached!;
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://login.microsoftonline.com/{Uri.EscapeDataString(bot.TenantId)}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = bot.AppId,
                ["client_secret"] = bot.AppSecret,
                ["scope"] = "https://api.botframework.com/.default"
            })
        };
        var response = await SendAsync(request, ChatDeliveryFailure.Retryable, ct);
        var token = response.GetProperty("access_token").GetString()!;
        var lifetime = response.GetProperty("expires_in").GetInt32() - TokenRefreshMarginSeconds;
        if (lifetime > 0)
        {
            cache.Set(bot, token, TimeSpan.FromSeconds(lifetime));
        }

        return token;
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage request, ChatDeliveryFailure interrupted, CancellationToken ct)
    {
        var response = await httpClientFactory.CreateClient(HttpClientName).SendRequestAsync(request, interrupted, ct);
        return response.IsSuccessStatusCode ? response.Body : throw response.ToException(GetErrorCode(response.Body));
    }

    // 连接器返回 {"error":{"code":…}} 或 {"errorCode":…}，令牌端点返回 {"error":"invalid_client"}
    private static string? GetErrorCode(JsonElement body)
    {
        if (body.TryGetProperty("error", out var error))
        {
            return error.ValueKind switch
            {
                JsonValueKind.String => error.GetString(),
                JsonValueKind.Object when error.TryGetProperty("code", out var code) => code.ToString(),
                _ => null
            };
        }

        return body.TryGetProperty("errorCode", out var errorCode) ? errorCode.ToString() : null;
    }
}
