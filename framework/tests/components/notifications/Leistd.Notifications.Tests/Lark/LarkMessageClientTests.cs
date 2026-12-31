using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Lark;
using Leistd.Notifications.Lark.Messages;
using Leistd.Notifications.Tests.TestDoubles;
using Leistd.TestBase.Doubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static Leistd.Notifications.Tests.TestDoubles.ChatHttpResponses;

namespace Leistd.Notifications.Tests.Lark;

/// <summary>Lark 发送客户端：请求形状、令牌缓存、失败归类与 Webhook 签名。</summary>
public sealed class LarkMessageClientTests : IDisposable
{
    private const string WebhookUrl = "https://open.larksuite.com/open-apis/bot/v2/hook/hook-token";
    private static readonly LarkAppCredentials App = new("cli_1", "secret-1");
    private static readonly ChatMessage Message = new("Payment is down", "Check now", "https://app.test/ops/1", "Open", NotificationUrgency.Urgent);

    private readonly CapturingHttpMessageHandler _handler = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _provider;
    private readonly ILarkMessageClient _client;

    // 发消息请求的应答，取令牌由 Respond 处理
    private Func<HttpResponseMessage> _reply = () => Json("""{"code":0,"data":{"message_id":"om_1"}}""");

    public LarkMessageClientTests()
    {
        _handler.Responder = Respond;
        var services = new ServiceCollection()
            .AddFakeLogging()
            .AddSingleton<TimeProvider>(_time)
            .AddLarkMessageClient();
        services.AddMemoryCache(options => options.Clock = new CacheClock(_time));
        services.AddHttpClient(LarkMessageClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _handler);
        _provider = services.BuildServiceProvider();
        _client = _provider.GetRequiredService<ILarkMessageClient>();
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public async Task A_personal_message_is_addressed_by_email_with_the_app_token()
    {
        Assert.Equal("om_1", await _client.SendToUserAsync(App, "ada@example.com", Message, "key-1"));

        Assert.Equal("""{"app_id":"cli_1","app_secret":"secret-1"}""", _handler.RequestBodies[0]);
        var request = _handler.Requests[1];
        Assert.Equal("https://open.larksuite.com/open-apis/im/v1/messages?receive_id_type=email", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer token-of-cli_1", request.Headers.Authorization!.ToString());
        var body = Body(1);
        Assert.Equal(
            ("ada@example.com", "interactive", "key-1"),
            (body.GetProperty("receive_id").GetString(), body.GetProperty("msg_type").GetString(), body.GetProperty("uuid").GetString()));

        // 卡片在应用接口里是 JSON 字符串，不是嵌套对象
        var card = JsonDocument.Parse(body.GetProperty("content").GetString()!).RootElement;
        Assert.Equal("red", card.GetProperty("header").GetProperty("template").GetString());
        Assert.Equal("Payment is down", card.GetProperty("header").GetProperty("title").GetProperty("content").GetString());
        var elements = card.GetProperty("elements");
        Assert.Equal("Check now", elements[0].GetProperty("text").GetProperty("content").GetString());
        var button = elements[1].GetProperty("actions")[0];
        Assert.Equal(("Open", "https://app.test/ops/1"), (button.GetProperty("text").GetProperty("content").GetString(), button.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task A_group_message_is_addressed_by_chat_id_and_shows_only_what_it_has()
    {
        await _client.SendToChatAsync(App, "oc_1", new ChatMessage("Recovered", LinkUrl: "https://app.test"));
        await _client.SendToChatAsync(App, "oc_1", new ChatMessage("Recovered"));

        Assert.EndsWith("receive_id_type=chat_id", _handler.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
        Assert.False(Body(1).TryGetProperty("uuid", out _));
        var card = JsonDocument.Parse(Body(1).GetProperty("content").GetString()!).RootElement;
        Assert.Equal("blue", card.GetProperty("header").GetProperty("template").GetString());
        var element = Assert.Single(card.GetProperty("elements").EnumerateArray());
        Assert.Equal("View details", element.GetProperty("actions")[0].GetProperty("text").GetProperty("content").GetString());
        Assert.Empty(JsonDocument.Parse(Body(2).GetProperty("content").GetString()!).RootElement.GetProperty("elements").EnumerateArray());
    }

    /// <summary>令牌按应用缓存、到期前换新；两套凭据各用各的，换了密钥不会继续用旧令牌。</summary>
    [Fact]
    public async Task Tokens_are_cached_per_credentials_and_renewed_before_expiry()
    {
        await _client.SendToChatAsync(App, "oc_1", Message);
        await _client.SendToChatAsync(App, "oc_1", Message);
        Assert.Equal(1, TokenRequests);

        await _client.SendToChatAsync(new LarkAppCredentials("cli_2", "secret-2"), "oc_1", Message);
        Assert.Equal("Bearer token-of-cli_2", _handler.Requests[^1].Headers.Authorization!.ToString());
        await _client.SendToChatAsync(App with { AppSecret = "rotated" }, "oc_1", Message);
        Assert.Equal(3, TokenRequests);

        _time.Advance(TimeSpan.FromSeconds(7200 - 299));
        await _client.SendToChatAsync(App, "oc_1", Message);
        Assert.Equal(4, TokenRequests);
    }

    [Theory]
    [InlineData(400, """{"code":230002,"msg":"bot out of group"}""", ChatDeliveryFailure.Rejected, "230002")]
    [InlineData(200, """{"code":19021,"msg":"sign match fail"}""", ChatDeliveryFailure.Rejected, "19021")]
    [InlineData(400, """{"code":230020}""", ChatDeliveryFailure.Retryable, "230020")]
    [InlineData(400, """{"code":230049}""", ChatDeliveryFailure.Unknown, "230049")]
    [InlineData(429, """{"code":99991400}""", ChatDeliveryFailure.Retryable, "99991400")]
    [InlineData(502, "<html>bad gateway</html>", ChatDeliveryFailure.Unknown, "502")]
    public async Task Refusals_are_classified_by_status_and_code(int status, string body, ChatDeliveryFailure failure, string code)
    {
        _reply = () =>
        {
            var response = Json(body, status);
            response.Headers.Add("x-ogw-ratelimit-reset", "52");
            return response;
        };

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToChatAsync(App, "oc_1", Message));

        Assert.Equal((failure, code), (error.Failure, error.Code));
        Assert.Equal(failure == ChatDeliveryFailure.Retryable ? TimeSpan.FromSeconds(52) : null, error.RetryAfter);
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, ChatDeliveryFailure.Retryable)]
    [InlineData(HttpRequestError.NameResolutionError, ChatDeliveryFailure.Retryable)]
    [InlineData(HttpRequestError.ResponseEnded, ChatDeliveryFailure.Unknown)]
    public async Task A_transport_failure_is_retryable_only_when_nothing_was_sent(HttpRequestError reason, ChatDeliveryFailure expected)
    {
        _reply = () => throw new HttpRequestException(reason);

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToWebhookAsync(WebhookUrl, null, Message));

        Assert.Equal((expected, (string?)null), (error.Failure, error.Code));
    }

    [Fact]
    public async Task A_timeout_has_an_unknown_outcome_and_is_not_resent()
    {
        _reply = () => throw new TaskCanceledException();

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToWebhookAsync(WebhookUrl, null, Message));

        Assert.Equal(ChatDeliveryFailure.Unknown, error.Failure);
        Assert.Single(_handler.Requests);
    }

    // 取令牌阶段断开时消息一定没有发出，与发送阶段的断开不是一回事
    [Fact]
    public async Task An_interrupted_token_request_is_retryable()
    {
        _handler.Responder = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded);

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToUserAsync(App, "ada@example.com", Message));

        Assert.Equal(ChatDeliveryFailure.Retryable, error.Failure);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_a_delivery_failure()
    {
        using var source = new CancellationTokenSource();
        _reply = () =>
        {
            source.Cancel();
            throw new OperationCanceledException(source.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.SendToWebhookAsync(WebhookUrl, null, Message, source.Token));
    }

    [Fact]
    public async Task A_webhook_message_is_signed_when_a_secret_is_given()
    {
        await _client.SendToWebhookAsync(WebhookUrl, "sign-secret", Message);
        await _client.SendToWebhookAsync(WebhookUrl, null, Message);

        Assert.Equal(WebhookUrl, _handler.Requests[0].RequestUri!.AbsoluteUri);
        Assert.Null(_handler.Requests[0].Headers.Authorization);
        var body = Body(0);
        var timestamp = _time.GetUtcNow().ToUnixTimeSeconds().ToString();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(timestamp + "\n" + "sign-secret"));
        Assert.Equal(
            (timestamp, Convert.ToBase64String(hmac.ComputeHash([]))),
            (body.GetProperty("timestamp").GetString(), body.GetProperty("sign").GetString()));
        Assert.Equal("red", body.GetProperty("card").GetProperty("header").GetProperty("template").GetString());
        Assert.False(Body(1).TryGetProperty("sign", out _));
    }

    [Fact]
    public async Task All_pages_of_chats_are_read()
    {
        _handler.Responder = request => request.RequestUri!.AbsolutePath.EndsWith("/chats", StringComparison.Ordinal)
            ? Json(request.RequestUri.Query.Contains("page_token=next%3D", StringComparison.Ordinal)
                ? """{"code":0,"data":{"items":[{"chat_id":"oc_2","name":"Sales"}],"has_more":false,"page_token":""}}"""
                : """{"code":0,"data":{"items":[{"chat_id":"oc_1","name":"Ops"}],"has_more":true,"page_token":"next="}}""")
            : Respond(request);

        Assert.Equal([new LarkChat("oc_1", "Ops"), new LarkChat("oc_2", "Sales")], await _client.ListChatsAsync(App));
    }

    /// <summary>Webhook 地址与密钥都是凭据：HTTP 工厂的默认请求日志会写出地址，异常与凭据的文本也不能带出来。</summary>
    [Fact]
    public async Task Secrets_do_not_reach_logs_or_exceptions()
    {
        _reply = () => Json("""{"code":19024,"msg":"hook-token"}""");

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToWebhookAsync(WebhookUrl, "sign-secret", Message));

        Assert.DoesNotContain("hook-token", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(_provider.GetFakeLogCollector().GetSnapshot(), log => log.Message.Contains("hook-token", StringComparison.Ordinal));
        Assert.DoesNotContain("secret-1", App.ToString(), StringComparison.Ordinal);
    }

    /// <summary>宿主开启 HttpClient 追踪时，默认处理器会把含密钥的路径写进追踪数据；对照请求证明监听有效。</summary>
    [Fact]
    public async Task The_webhook_address_does_not_reach_traces()
    {
        await using var probe = await HttpTraceProbe.StartAsync();
        await using var provider = new ServiceCollection().AddLarkMessageClient().BuildServiceProvider();
        using var plainClient = new HttpClient();

        await plainClient.GetAsync($"{probe.BaseUrl}/plain");
        await provider.GetRequiredService<ILarkMessageClient>().SendToWebhookAsync($"{probe.BaseUrl}/hook/hook-token", null, new ChatMessage("Recovered"));

        Assert.Equal(["/plain", "/hook/hook-token"], probe.ReceivedPaths);
        Assert.Equal([$"{probe.BaseUrl}/plain"], probe.TracedUrls);
    }

    private int TokenRequests => _handler.Requests.Count(IsTokenRequest);

    private JsonElement Body(int index) => JsonDocument.Parse(_handler.RequestBodies[index]!).RootElement;

    private static bool IsTokenRequest(HttpRequestMessage request)
        => request.RequestUri!.AbsoluteUri == "https://open.larksuite.com/open-apis/auth/v3/tenant_access_token/internal";

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (!IsTokenRequest(request))
        {
            return _reply();
        }

        var appId = JsonDocument.Parse(_handler.RequestBodies[^1]!).RootElement.GetProperty("app_id").GetString();
        return Json($$"""{"code":0,"msg":"ok","tenant_access_token":"token-of-{{appId}}","expire":7200}""");
    }
}
