using System.Net.Http.Headers;
using System.Text.Json;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Teams;
using Leistd.Notifications.Teams.Messages;
using Leistd.Notifications.Tests.TestDoubles;
using Leistd.TestBase.Doubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static Leistd.Notifications.Tests.TestDoubles.ChatHttpResponses;

namespace Leistd.Notifications.Tests.Teams;

/// <summary>Teams 发送客户端：请求形状、令牌缓存与失败归类。</summary>
public sealed class TeamsMessageClientTests : IDisposable
{
    private const string WebhookUrl = "https://flows.test/workflows/hook-token?sig=hook-signature";
    private static readonly TeamsBotCredentials Bot = new("app-1", "secret-1", "tenant-1");
    private static readonly ChatMessage Message = new("Payment is down", "First\nSecond", "https://app.test/ops/1", "Open", NotificationUrgency.Urgent);

    private readonly CapturingHttpMessageHandler _handler = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _provider;
    private readonly ITeamsMessageClient _client;

    // 发消息请求的应答，取令牌与建会话由 Respond 处理
    private Func<HttpResponseMessage> _reply = () => Json("""{"id":"activity-1"}""", 201);

    public TeamsMessageClientTests()
    {
        _handler.Responder = Respond;
        var services = new ServiceCollection()
            .AddFakeLogging()
            .AddTeamsMessageClient();
        services.AddMemoryCache(options => options.Clock = new CacheClock(_time));
        services.AddHttpClient(TeamsMessageClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _handler);
        _provider = services.BuildServiceProvider();
        _client = _provider.GetRequiredService<ITeamsMessageClient>();
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public async Task A_personal_message_opens_the_conversation_first()
    {
        Assert.Equal("activity-1", await _client.SendToUserAsync(Bot, "oid-1", Message));

        Assert.Equal(
            [
                "https://login.microsoftonline.com/tenant-1/oauth2/v2.0/token",
                "https://smba.trafficmanager.net/teams/v3/conversations",
                "https://smba.trafficmanager.net/teams/v3/conversations/a%3A1/activities"
            ],
            _handler.Requests.Select(request => request.RequestUri!.AbsoluteUri));
        Assert.Equal(
            "grant_type=client_credentials&client_id=app-1&client_secret=secret-1&scope=https%3A%2F%2Fapi.botframework.com%2F.default",
            _handler.RequestBodies[0]);
        Assert.Equal(
            """{"bot":{"id":"28:app-1"},"members":[{"id":"oid-1"}],"channelData":{"tenant":{"id":"tenant-1"}}}""",
            _handler.RequestBodies[1]);
        Assert.All(_handler.Requests.Skip(1), request => Assert.Equal("Bearer token-of-app-1", request.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task The_card_shows_the_title_color_the_lines_and_the_button()
    {
        await _client.SendToConversationAsync(Bot, "19:x@thread.tacv2", "https://smba.trafficmanager.net/amer/", Message);

        Assert.Equal(
            "https://smba.trafficmanager.net/amer/v3/conversations/19%3Ax%40thread.tacv2/activities",
            _handler.Requests[1].RequestUri!.AbsoluteUri);
        Assert.Equal("Payment is down", Body(1).GetProperty("summary").GetString());
        var card = Card(1);
        var runs = card.GetProperty("body").EnumerateArray().Select(block => block.GetProperty("inlines")[0]).ToList();
        Assert.Equal("Attention", runs[0].GetProperty("color").GetString());
        Assert.Equal(["Payment is down", "First", "Second"], runs.Select(run => run.GetProperty("text").GetString()));
        var action = Assert.Single(card.GetProperty("actions").EnumerateArray());
        Assert.Equal(
            ("Action.OpenUrl", "Open", "https://app.test/ops/1"),
            (action.GetProperty("type").GetString(), action.GetProperty("title").GetString(), action.GetProperty("url").GetString()));
    }

    /// <summary>工作流受理后返回 202 且没有正文，按成功处理。</summary>
    [Fact]
    public async Task A_webhook_message_carries_only_the_card()
    {
        _reply = () => Json(string.Empty, 202);

        await _client.SendToWebhookAsync(WebhookUrl, new ChatMessage("Recovered"));

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(WebhookUrl, request.RequestUri!.AbsoluteUri);
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("message", Body(0).GetProperty("type").GetString());
        var card = Card(0);
        Assert.Equal("Accent", Assert.Single(card.GetProperty("body").EnumerateArray()).GetProperty("inlines")[0].GetProperty("color").GetString());
        Assert.False(card.TryGetProperty("actions", out _));
    }

    [Fact]
    public async Task Tokens_are_cached_per_credentials_and_renewed_before_expiry()
    {
        await _client.SendToConversationAsync(Bot, "c", null, Message);
        await _client.SendToConversationAsync(Bot, "c", null, Message);
        Assert.Equal(1, TokenRequests);

        await _client.SendToConversationAsync(Bot with { TenantId = "tenant-2" }, "c", null, Message);
        await _client.SendToConversationAsync(new TeamsBotCredentials("app-2", "secret-2", "tenant-1"), "c", null, Message);
        Assert.Equal(3, TokenRequests);
        Assert.Equal("Bearer token-of-app-2", _handler.Requests[^1].Headers.Authorization!.ToString());

        _time.Advance(TimeSpan.FromSeconds(3600 - 299));
        await _client.SendToConversationAsync(Bot, "c", null, Message);
        Assert.Equal(4, TokenRequests);
    }

    [Theory]
    [InlineData(403, """{"error":{"code":"ForbiddenOperationException","message":"x"}}""", ChatDeliveryFailure.Rejected, "ForbiddenOperationException")]
    [InlineData(403, """{"errorCode":209,"message":"x"}""", ChatDeliveryFailure.Rejected, "209")]
    [InlineData(429, "", ChatDeliveryFailure.Retryable, "429")]
    [InlineData(412, "", ChatDeliveryFailure.Retryable, "412")]
    [InlineData(504, "", ChatDeliveryFailure.Unknown, "504")]
    public async Task Refusals_are_classified_by_status(int status, string body, ChatDeliveryFailure failure, string code)
    {
        _reply = () =>
        {
            var response = Json(body, status);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return response;
        };

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToConversationAsync(Bot, "c", null, Message));

        Assert.Equal((failure, code), (error.Failure, error.Code));
        Assert.Equal(failure == ChatDeliveryFailure.Retryable ? TimeSpan.FromSeconds(7) : null, error.RetryAfter);
    }

    /// <summary>重试时刻按对方响应里的时钟换算成时长，本机时钟不准也不影响。</summary>
    [Fact]
    public async Task A_retry_date_is_measured_against_the_clock_of_the_platform()
    {
        var platformNow = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _reply = () =>
        {
            var response = Json(string.Empty, 429);
            response.Headers.Date = platformNow;
            response.Headers.RetryAfter = new RetryConditionHeaderValue(platformNow.AddMinutes(1));
            return response;
        };

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToConversationAsync(Bot, "c", null, Message));

        Assert.Equal(TimeSpan.FromMinutes(1), error.RetryAfter);
    }

    [Fact]
    public async Task Rejected_credentials_report_the_error_of_the_token_endpoint()
    {
        _handler.Responder = _ => Json("""{"error":"invalid_client","error_description":"secret-1 is wrong"}""", 401);

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToUserAsync(Bot, "oid-1", Message));

        Assert.Equal((ChatDeliveryFailure.Rejected, "invalid_client"), (error.Failure, error.Code));
        Assert.DoesNotContain("secret-1", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_webhook_timeout_has_an_unknown_outcome_and_leaks_no_address()
    {
        _reply = () => throw new TaskCanceledException();

        var error = await Assert.ThrowsAsync<ChatDeliveryException>(() => _client.SendToWebhookAsync(WebhookUrl, Message));

        Assert.Equal(ChatDeliveryFailure.Unknown, error.Failure);
        Assert.Single(_handler.Requests);
        Assert.DoesNotContain("hook-", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(_provider.GetFakeLogCollector().GetSnapshot(), log => log.Message.Contains("hook-", StringComparison.Ordinal));
        Assert.DoesNotContain("secret-1", Bot.ToString(), StringComparison.Ordinal);
    }

    /// <summary>宿主开启 HttpClient 追踪时，默认处理器会把含密钥的路径写进追踪数据；对照请求证明监听有效。</summary>
    [Fact]
    public async Task The_webhook_address_does_not_reach_traces()
    {
        await using var probe = await HttpTraceProbe.StartAsync();
        await using var provider = new ServiceCollection().AddTeamsMessageClient().BuildServiceProvider();
        using var plainClient = new HttpClient();

        await plainClient.GetAsync($"{probe.BaseUrl}/plain");
        await provider.GetRequiredService<ITeamsMessageClient>().SendToWebhookAsync($"{probe.BaseUrl}/hook/hook-token", new ChatMessage("Recovered"));

        Assert.Equal(["/plain", "/hook/hook-token"], probe.ReceivedPaths);
        Assert.Equal([$"{probe.BaseUrl}/plain"], probe.TracedUrls);
    }

    private int TokenRequests => _handler.Requests.Count(request => request.RequestUri!.Host == "login.microsoftonline.com");

    private JsonElement Body(int index) => JsonDocument.Parse(_handler.RequestBodies[index]!).RootElement;

    private JsonElement Card(int index)
    {
        var attachment = Assert.Single(Body(index).GetProperty("attachments").EnumerateArray());
        Assert.Equal("application/vnd.microsoft.card.adaptive", attachment.GetProperty("contentType").GetString());
        return attachment.GetProperty("content");
    }

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (request.RequestUri!.Host == "login.microsoftonline.com")
        {
            var appId = _handler.RequestBodies[^1]!.Split('&').Single(pair => pair.StartsWith("client_id=", StringComparison.Ordinal))[10..];
            return Json($$"""{"token_type":"Bearer","expires_in":3600,"access_token":"token-of-{{appId}}"}""");
        }

        return request.RequestUri.AbsolutePath.EndsWith("/v3/conversations", StringComparison.Ordinal) ? Json("""{"id":"a:1"}""", 201) : _reply();
    }
}
