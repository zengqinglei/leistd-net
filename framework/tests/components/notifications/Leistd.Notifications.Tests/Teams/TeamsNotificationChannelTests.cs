using System.Text.Json;
using Leistd.BackgroundJobs.Queues;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Teams;
using Leistd.Notifications.Teams.Channels;
using Leistd.Notifications.Teams.Installations;
using Leistd.Notifications.Teams.Messages;
using Leistd.Notifications.Teams.Options;
using Leistd.Notifications.Recipients;
using Leistd.Notifications.Tests.TestDoubles;
using Leistd.TestBase.Assertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Leistd.Notifications.Tests.Teams;

/// <summary>Teams 渠道：读配置节、解析收件地址、经后台队列交给发送客户端。</summary>
public sealed class TeamsNotificationChannelTests
{
    private static readonly NotificationOutputDto Notification = new()
    {
        Id = "n1", Title = "Alert", Content = "Check now", Link = "/ops/1", Urgency = NotificationUrgency.Urgent, CreationTime = DateTime.UtcNow
    };

    private static readonly ChatMessage ToMember = new("Alert", "Check now", "https://app.test/ops/1", "Open", NotificationUrgency.Urgent);

    // 群里的人不一定有权看详情，正文不发到群
    private static readonly ChatMessage ToChat = ToMember with { Text = null };

    private readonly DeferredQueue _queue = new();
    private readonly RecordingTeamsClient _client = new();

    [Fact]
    public async Task A_member_is_reached_by_object_id_through_the_queue()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        await Channel(scope).DeliverAsync("u1", Notification);

        Assert.Empty(_client.Sent);
        await _queue.DrainAsync(provider);
        Assert.Equal([("user", "app-1", "oid-1", ToMember)], _client.Sent);
    }

    [Theory]
    [InlineData(null, "app-1")]
    [InlineData("oid-1", null)]
    public async Task Without_an_address_or_app_credentials_nothing_is_sent(string? objectId, string? appId)
    {
        using var provider = Build(objectId, appId);
        using var scope = provider.CreateScope();

        await Channel(scope).DeliverAsync("u1", Notification);

        Assert.Empty(_queue.Items);
    }

    [Theory]
    [InlineData("19:x@thread.tacv2", "conversation", "app-1")]
    [InlineData("https://flows.test/workflows/x", "webhook", null)]
    public async Task A_chat_address_is_either_a_conversation_id_or_a_webhook(string address, string kind, string? credential)
    {
        using var provider = Build();
        using var scope = provider.CreateScope();

        await ((INotificationChatChannel)Channel(scope)).DeliverToChatAsync(address, Notification);
        await _queue.DrainAsync(provider);

        Assert.Equal([(kind, credential, address, ToChat)], _client.Sent);
    }

    [Fact]
    public async Task A_conversation_id_without_bot_credentials_fails()
    {
        using var provider = Build(appId: null);
        using var scope = provider.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((INotificationChatChannel)Channel(scope)).DeliverToChatAsync("19:x@thread.tacv2", Notification));
    }

    [Theory]
    [InlineData("AppSecret", null)]
    [InlineData("TenantId", null)]
    [InlineData("PublicBaseUrl", "app.test")]
    public void Invalid_options_are_reported_with_the_bound_section(string key, string? value)
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Chat:Teams:AppId"] = "app-1", ["Chat:Teams:AppSecret"] = "secret-1", ["Chat:Teams:TenantId"] = "tenant-1", [$"Chat:Teams:{key}"] = value
            }).Build())
            .AddTeamsNotifications(configSectionPath: "Chat:Teams");

        var error = Assert.Throws<OptionsValidationException>(
            () => services.BuildServiceProvider().GetRequiredService<IOptions<TeamsNotificationOptions>>().Value);

        Assert.Contains($"Chat:Teams:{key}", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_channel_is_scoped_and_the_client_can_be_registered_alone()
    {
        var services = new ServiceCollection().AddTeamsMessageClient();
        services.AssertSingle<ITeamsMessageClient>(ServiceLifetime.Singleton);
        services.AssertSingle<ITeamsActivityReader>(ServiceLifetime.Singleton);
        services.AssertNotRegistered<INotificationChannel>();

        services.AddTeamsNotifications();

        services.AssertSingle<ITeamsMessageClient>(ServiceLifetime.Singleton);
        services.AssertSingle<INotificationChannel>(ServiceLifetime.Scoped);
        services.AssertImplementedBy<INotificationChannel, TeamsNotificationChannel>();
    }

    [Fact]
    public void Registration_is_idempotent()
        => ServiceCollectionAssertions.AssertIdempotent(services => services.AddTeamsNotifications());

    [Fact]
    public void Repeated_registration_with_another_section_is_rejected()
        => Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddTeamsNotifications().AddTeamsNotifications(configSectionPath: "Chat:Teams"));

    // 宿主自己的发送客户端（如转交投递服务）不能被默认实现盖掉
    [Fact]
    public void A_client_registered_by_the_host_is_kept()
    {
        var services = new ServiceCollection().AddSingleton<ITeamsMessageClient, RecordingTeamsClient>().AddTeamsNotifications();

        services.AssertImplementedBy<ITeamsMessageClient, RecordingTeamsClient>();
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<ITeamsActivityReader>());
    }

    private static INotificationChannel Channel(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<INotificationChannel>();

    private ServiceProvider Build(string? objectId = "oid-1", string? appId = "app-1") => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Leistd:Notifications:Teams:AppId"] = appId,
            ["Leistd:Notifications:Teams:AppSecret"] = appId is null ? null : "secret-1",
            ["Leistd:Notifications:Teams:TenantId"] = appId is null ? null : "tenant-1",
            ["Leistd:Notifications:Teams:PublicBaseUrl"] = "https://app.test",
            ["Leistd:Notifications:Teams:LinkText"] = "Open"
        }).Build())
        .AddSingleton<IBackgroundTaskQueue>(_queue)
        .AddSingleton<ITeamsMessageClient>(_client)
        .AddSingleton<INotificationRecipientResolver>(new FixedRecipientResolver(TeamsNotificationChannel.ChannelName, objectId))
        .AddTeamsNotifications()
        .BuildServiceProvider();

    private sealed class RecordingTeamsClient : ITeamsMessageClient
    {
        public List<(string Kind, string? Credential, string Address, ChatMessage Message)> Sent { get; } = [];

        public Task<string> SendToUserAsync(TeamsBotCredentials bot, string userObjectId, ChatMessage message, CancellationToken ct = default)
        {
            Sent.Add(("user", bot.AppId, userObjectId, message));
            return Task.FromResult("activity-1");
        }

        public Task<string> SendToConversationAsync(
            TeamsBotCredentials bot, string conversationId, string? serviceUrl, ChatMessage message, CancellationToken ct = default)
        {
            Sent.Add(("conversation", bot.AppId, conversationId, message));
            return Task.FromResult("activity-1");
        }

        public Task SendToWebhookAsync(string webhookUrl, ChatMessage message, CancellationToken ct = default)
        {
            Sent.Add(("webhook", null, webhookUrl, message));
            return Task.CompletedTask;
        }
    }
}
