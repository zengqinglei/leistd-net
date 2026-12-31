using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Leistd.Notifications.Chats;

// 聊天平台的一次响应，正文已解析成 JSON 对象
internal sealed record ChatHttpResponse(int StatusCode, HttpResponseHeaders Headers, JsonElement Body, ChatDeliveryFailure Interrupted)
{
    public bool IsSuccessStatusCode => StatusCode is >= 200 and < 300;

    // 平台错误码已说明结果时由调用方传入 known，否则按状态码判断：
    // 429 限流与 412 并发冲突都没有执行；5xx 与 408 说不准是否已经执行
    public ChatDeliveryException ToException(string? code, ChatDeliveryFailure? known = null)
    {
        var failure = known ?? StatusCode switch
        {
            429 or 412 => ChatDeliveryFailure.Retryable,
            408 or >= 500 => Interrupted,
            _ => ChatDeliveryFailure.Rejected
        };
        code ??= StatusCode.ToString(CultureInfo.InvariantCulture);
        return new ChatDeliveryException(
            failure,
            $"The chat platform did not accept the request (HTTP {StatusCode}, code {code}).",
            code,
            failure == ChatDeliveryFailure.Retryable ? RetryAfter : null);
    }

    private TimeSpan? RetryAfter => Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        // 与对方自己的 Date 头相减，不受两边时钟偏差影响
        { Date: { } date } when Headers.Date is { } now && date > now => date - now,
        // Lark 用自己的响应头给出恢复秒数
        _ => Headers.TryGetValues("x-ogw-ratelimit-reset", out var values)
             && int.TryParse(values.FirstOrDefault(), CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null
    };
}
