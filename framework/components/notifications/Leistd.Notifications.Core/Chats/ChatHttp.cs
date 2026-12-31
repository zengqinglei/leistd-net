using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Leistd.Notifications.Chats;

// 聊天平台接口共用的 HTTP 往返：把传输失败归成 ChatDeliveryException，响应交给各平台按自己的错误码判断。
// 异常文本不带请求地址：Webhook 地址本身就是凭据。
internal static class ChatHttp
{
    // 给调用方的单次请求上限；整体期限由调用方的取消令牌决定
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public static HttpRequestMessage CreateRequest(HttpMethod method, string url, object? body = null, string? accessToken = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return request;
    }

    // interrupted：请求发出后没有得到结果时的分类。发送消息为 Unknown；取令牌、查询等没有副作用的请求为 Retryable
    public static async Task<ChatHttpResponse> SendRequestAsync(
        this HttpClient client,
        HttpRequestMessage request,
        ChatDeliveryFailure interrupted,
        CancellationToken ct)
    {
        try
        {
            using var response = await client.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            return new ChatHttpResponse((int)response.StatusCode, response.Headers, ParseJson(text), interrupted);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new ChatDeliveryException(interrupted, "The chat platform did not respond in time.", innerException: exception);
        }
        catch (HttpRequestException exception)
        {
            var notSent = exception.HttpRequestError is HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError
                or HttpRequestError.ProxyTunnelError;
            throw new ChatDeliveryException(
                notSent ? ChatDeliveryFailure.Retryable : interrupted,
                notSent ? "Could not connect to the chat platform." : "The connection to the chat platform was interrupted.",
                innerException: exception);
        }
    }

    // 不是 JSON 对象时返回空对象，各平台读不到自己的字段即按状态码处理
    private static JsonElement ParseJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document.RootElement.Clone();
            }
        }
        catch (JsonException)
        {
        }

        return JsonElement.Parse("{}");
    }
}
