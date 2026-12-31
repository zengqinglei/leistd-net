using System.Text.Json;
using Leistd.BackgroundJobs.Queues;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Lark;
using Leistd.Notifications.Lark.Channels;
using Leistd.Notifications.Lark.Messages;
using Leistd.Notifications.Lark.Options;
using Leistd.Notifications.Recipients;
using Leistd.Notifications.Tests.TestDoubles;
using Leistd.TestBase.Assertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Leistd.Notifications.Tests.Lark;

/// <summary>Lark 渠道：读配置节、解析收件地址、经后台队列交给发送客户端。</summary>
public sealed class LarkNotificationChannelTests
{
    private static readonly NotificationOutputDto Notification = new()
    {
        Id = "n1", Title = "Alert", Content = "Check now", Link = "/ops/1", Urgency = NotificationUrgency.Urgent, CreationTime = DateTime.UtcNow
    };

    private static readonly ChatMessage ToMember = new("Alert", "Check now", "https://app.test/ops/1", "Open", NotificationUrgency.Urgent);

    // 群里的人不一定有权看详情，正文不发到群
    private static readonly ChatMessage ToChat = ToMember with { Text = null };

    private readonly DeferredQueue _queue = new();
    private readonly RecordingLarkClient _client = new();

    [Fact]
    public async Task A_member_is_reached_by_work_email_through_the_queue()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        await Channel(scope).DeliverAsync("u1", Notification);

        Assert.Empty(_client.Sent);
        await _queue.DrainAsync(provider);
        Assert.Equal([("user", "cli_1", "ada@example.com", ToMember, "n1")], _client.Sent);
    }

    [Theory]
    [InlineData(null, "cli_1")]
    [InlineData("ada@example.com", null)]
    public async Task Without_an_address_or_app_credentials_nothing_is_sent(string? email, string? appId)
    {
        using var provider = Build(email, appId);
        using var scope = provider.CreateScope();

        await Channel(scope).DeliverAsync("u1", Notification);

        Assert.Empty(_queue.Items);
    }

    [Theory]
    [InlineData("oc_1", "chat", "cli_1", "n1")]
    [InlineData("https://open.larksuite.com/open-apis/bot/v2/hook/x", "webhook", "sign-secret", null)]
    public async Task A_chat_address_is_either_a_chat_id_or_a_webhook(string address, string kind, string credential, string? key)
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        await ((INotificationChatChannel)Channel(scope)).DeliverToChatAsync(address, Notification);
        await _queue.DrainAsync(provider);

        Assert.Equal([(kind, credential, address, ToChat, key)], _client.Sent);
    }

    [Fact]
    public async Task A_chat_id_without_app_credentials_fails()
    {
        using var provider = Build(appId: null);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((INotificationChatChannel)Channel(scope)).DeliverToChatAsync("oc_1", Notification));
    }

    [Theory]
    [InlineData("AppSecret", null)]
    [InlineData("PublicBaseUrl", "app.test")]
    public void Invalid_options_are_reported_with_the_bound_section(string key, string? value)
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Chat:Lark:AppId"] = "cli_1", ["Chat:Lark:AppSecret"] = "secret-1", [$"Chat:Lark:{key}"] = value
            }).Build())
            .AddLarkNotifications(configSectionPath: "Chat:Lark");

        var error = Assert.Throws<OptionsValidationException>(
            () => services.BuildServiceProvider().GetRequiredService<IOptions<LarkNotificationOptions>>().Value);

        Assert.Contains($"Chat:Lark:{key}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_channel_is_scoped_and_the_client_can_be_registered_alone()
    {
        var services = new ServiceCollection().AddLarkMessageClient();
        services.AssertSingle<ILarkMessageClient>(ServiceLifetime.Singleton);
        services.AssertNotRegistered<INotificationChannel>();

        services.AddLarkNotifications();

        services.AssertSingle<ILarkMessageClient>(ServiceLifetime.Singleton);
        services.AssertSingle<INotificationChannel>(ServiceLifetime.Scoped);
        services.AssertImplementedBy<INotificationChannel, LarkNotificationChannel>();
    }

    [Fact]
    public void Registration_is_idempotent()
        => ServiceCollectionAssertions.AssertIdempotent(services => services.AddLarkNotifications());

    [Fact]
    public void Repeated_registration_with_another_section_is_rejected()
        => Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddLarkNotifications().AddLarkNotifications(configSectionPath: "Chat:Lark"));

    // 宿主自己的发送客户端（如转交投递服务）不能被默认实现盖掉
    [Fact]
    public void A_client_registered_by_the_host_is_kept()
    {
        var services = new ServiceCollection().AddSingleton<ILarkMessageClient, RecordingLarkClient>().AddLarkNotifications();

        services.AssertImplementedBy<ILarkMessageClient, RecordingLarkClient>();
    }

    private static INotificationChannel Channel(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<INotificationChannel>();

    private ServiceProvider Build(string? email = "ada@example.com", string? appId = "cli_1") => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Leistd:Notifications:Lark:AppId"] = appId,
            ["Leistd:Notifications:Lark:AppSecret"] = appId is null ? null : "secret-1",
            ["Leistd:Notifications:Lark:WebhookSigningSecret"] = "sign-secret",
            ["Leistd:Notifications:Lark:PublicBaseUrl"] = "https://app.test",
            ["Leistd:Notifications:Lark:LinkText"] = "Open"
        }).Build())
        .AddSingleton<IBackgroundTaskQueue>(_queue)
        .AddSingleton<ILarkMessageClient>(_client)
        .AddSingleton<INotificationRecipientResolver>(new FixedRecipientResolver(LarkNotificationChannel.ChannelName, email))
        .AddLarkNotifications()
        .BuildServiceProvider();

    private sealed class RecordingLarkClient : ILarkMessageClient
    {
        public List<(string Kind, string? Credential, string Address, ChatMessage Message, string? Key)> Sent { get; } = [];

        public Task<string> SendToUserAsync(LarkAppCredentials app, string email, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default)
        {
            Sent.Add(("user", app.AppId, email, message, idempotencyKey));
            return Task.FromResult("om_1");
        }

        public Task<string> SendToChatAsync(LarkAppCredentials app, string chatId, ChatMessage message, string? idempotencyKey = null, CancellationToken ct = default)
        {
            Sent.Add(("chat", app.AppId, chatId, message, idempotencyKey));
            return Task.FromResult("om_1");
        }

        public Task SendToWebhookAsync(string webhookUrl, string? signingSecret, ChatMessage message, CancellationToken ct = default)
        {
            Sent.Add(("webhook", signingSecret, webhookUrl, message, null));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<LarkChat>> ListChatsAsync(LarkAppCredentials app, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<LarkChat>>([]);
    }
}
