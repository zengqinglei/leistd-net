using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Leistd.Notifications.Chats;
using Microsoft.Extensions.Caching.Memory;

namespace Leistd.Notifications.Lark.Messages;

internal sealed class LarkMessageClient(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    TimeProvider timeProvider) : ILarkMessageClient
{
    internal const string HttpClientName = "Leistd.Notifications.Lark";

    private const string ApiBaseUrl = "https://open.larksuite.com/open-apis";

    // 令牌到期前提前换新；剩余不足 30 分钟时平台才签发新令牌，提前量须小于它
    private const int TokenRefreshMarginSeconds = 300;

    /// <inheritdoc />
    public Task<string> SendToUserAsync(LarkAppCredentials app, string email, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default)
        => SendMessageAsync(app, "email", email, message, idempotencyKey, ct);

    /// <inheritdoc />
    public Task<string> SendToChatAsync(LarkAppCredentials app, string chatId, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default)
        => SendMessageAsync(app, "chat_id", chatId, message, idempotencyKey, ct);

    /// <inheritdoc />
    public async Task SendToWebhookAsync(string webhookUrl, string? signingSecret, ChatMessage message, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object>
        {
            ["msg_type"] = "interactive",
            ["card"] = LarkCard.Create(message)
        };
        if (!string.IsNullOrEmpty(signingSecret))
        {
            var timestamp = timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            body["timestamp"] = timestamp;
            body["sign"] = Sign(timestamp, signingSecret);
        }

        await SendAsync(HttpMethod.Post, webhookUrl, body, accessToken: null, ChatDeliveryFailure.Unknown, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LarkChat>> ListChatsAsync(LarkAppCredentials app, CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(app, ct);
        var chats = new List<LarkChat>();
        string? pageToken = null;
        do
        {
            var url = $"{ApiBaseUrl}/im/v1/chats?page_size=100";
            if (pageToken is not null)
            {
                url += $"&page_token={Uri.EscapeDataString(pageToken)}";
            }

            var data = (await SendAsync(HttpMethod.Get, url, body: null, token, ChatDeliveryFailure.Retryable, ct)).GetProperty("data");
            if (data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                chats.AddRange(items.EnumerateArray().Select(item => new LarkChat(
                    item.GetProperty("chat_id").GetString()!,
                    item.GetProperty("name").GetString()!)));
            }

            pageToken = data.GetProperty("has_more").GetBoolean() ? data.GetProperty("page_token").GetString() : null;
        }
        while (pageToken is not null);

        return chats;
    }

    // 以“时间戳 + 换行 + 密钥”为 HMAC-SHA256 的密钥，对空内容求摘要
    internal static string Sign(string timestamp, string secret)
        => Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes($"{timestamp}\n{secret}"), Array.Empty<byte>()));

    private async Task<string> SendMessageAsync(
        LarkAppCredentials app,
        string receiveIdType,
        string receiveId,
        ChatMessage message,
        string? idempotencyKey,
        CancellationToken ct)
    {
        var token = await GetAccessTokenAsync(app, ct);
        var body = new Dictionary<string, object>
        {
            ["receive_id"] = receiveId,
            ["msg_type"] = "interactive",
            ["content"] = JsonSerializer.Serialize(LarkCard.Create(message))
        };
        if (idempotencyKey is not null)
        {
            body["uuid"] = idempotencyKey;
        }

        var response = await SendAsync(
            HttpMethod.Post,
            $"{ApiBaseUrl}/im/v1/messages?receive_id_type={receiveIdType}",
            body,
            token,
            ChatDeliveryFailure.Unknown,
            ct);
        return response.GetProperty("data").GetProperty("message_id").GetString()!;
    }

    // 以整份凭据为缓存键：换了密钥就重新取令牌，不会拿旧令牌掩盖错误的新密钥
    private async Task<string> GetAccessTokenAsync(LarkAppCredentials app, CancellationToken ct)
    {
        if (cache.TryGetValue(app, out string? cached))
        {
            return cached!;
        }

        var response = await SendAsync(
            HttpMethod.Post,
            $"{ApiBaseUrl}/auth/v3/tenant_access_token/internal",
            new { app_id = app.AppId, app_secret = app.AppSecret },
            accessToken: null,
            ChatDeliveryFailure.Retryable,
            ct);
        var token = response.GetProperty("tenant_access_token").GetString()!;
        var lifetime = response.GetProperty("expire").GetInt32() - TokenRefreshMarginSeconds;
        if (lifetime > 0)
        {
            cache.Set(app, token, TimeSpan.FromSeconds(lifetime));
        }

        return token;
    }

    // 部分错误码以 HTTP 400 返回，看状态码会误判成明确拒绝
    private static ChatDeliveryFailure? OutcomeOf(string? code) => code switch
    {
        // 通用频控、单个会话的发送频控、自定义机器人频控
        "99991400" or "230020" or "11232" => ChatDeliveryFailure.Retryable,
        // 同一幂等键的上一次请求仍在发送
        "230049" => ChatDeliveryFailure.Unknown,
        _ => null
    };

    private async Task<JsonElement> SendAsync(
        HttpMethod method,
        string url,
        object? body,
        string? accessToken,
        ChatDeliveryFailure interrupted,
        CancellationToken ct)
    {
        using var request = ChatHttp.CreateRequest(method, url, body, accessToken);
        var response = await httpClientFactory.CreateClient(HttpClientName).SendRequestAsync(request, interrupted, ct);
        var code = response.Body.TryGetProperty("code", out var value) ? value.ToString() : null;
        if (response.IsSuccessStatusCode && code == "0")
        {
            return response.Body;
        }

        throw response.ToException(code, OutcomeOf(code));
    }
}
