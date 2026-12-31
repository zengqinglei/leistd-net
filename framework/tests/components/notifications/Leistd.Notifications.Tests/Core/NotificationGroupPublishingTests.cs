using System.Text.Json;
using Leistd.Notifications.Channels;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Groups;
using Leistd.Notifications.Publishing;
using Leistd.Notifications.Stores;
using Leistd.Notifications.Tests.TestDoubles;
using Leistd.TestBase.Doubles;
using Leistd.Timing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Leistd.Notifications.Tests.Core;

/// <summary>发给组：成员逐人投递并写历史，外部群每群一条；单个目标失败不影响其余。</summary>
public sealed class NotificationGroupPublishingTests
{
    private readonly RecordingNotificationStore _store = new();
    private readonly RecordingChatChannel _chat = new();
    private readonly List<string?> _rendered = [];

    [Fact]
    public async Task Each_member_receives_their_own_rendering_once()
    {
        await PublishAsync(new NotificationGroup(["u1", "u2", "u1"], []));

        Assert.Equal([("u1", "for u1"), ("u2", "for u2")], _store.Saved.Select(saved => (saved.UserId, saved.Notification.Title)));
        Assert.Equal(["u1", "u2"], _rendered);
    }

    // 各渠道拿标识防重：两个群共用一个标识时，第二个群会被平台当成重复请求吞掉
    [Fact]
    public async Task Each_chat_receives_one_message_rendered_once_without_history()
    {
        await PublishAsync(new NotificationGroup([], [new("Chat", "a"), new("Chat", "b"), new("Chat", "a")]));

        Assert.Equal(["a", "b"], _chat.ToChat.Select(delivery => delivery.Address));
        Assert.All(_chat.ToChat, delivery => Assert.Equal("for chats", delivery.Notification.Title));
        Assert.Equal(2, _chat.ToChat.Select(delivery => delivery.Notification.Id).Distinct().Count());
        Assert.Equal([null], _rendered);
        Assert.Empty(_store.Saved);
    }

    [Theory]
    [InlineData(NotificationGroupTargets.All, 1, 1)]
    [InlineData(NotificationGroupTargets.Members, 1, 0)]
    [InlineData(NotificationGroupTargets.Chats, 0, 1)]
    public async Task Only_the_selected_targets_receive_the_notification(NotificationGroupTargets targets, int members, int chats)
    {
        await PublishAsync(new NotificationGroup(["u1"], [new("Chat", "a")]), targets);

        Assert.Equal((members, chats), (_store.Saved.Count, _chat.ToChat.Count));
    }

    [Fact]
    public async Task A_failing_member_or_chat_does_not_stop_the_others()
    {
        _store.FailingUserIds.Add("u1");
        _chat.FailingAddresses.Add("https://hook.test/secret");

        var logs = await PublishAsync(new NotificationGroup(
            ["u1", "u2"],
            [new("Chat", "https://hook.test/secret"), new("Unregistered", "b"), new("Chat", "c")]));

        Assert.Equal(["u2"], _store.Saved.Select(saved => saved.UserId));
        Assert.Equal(["c"], _chat.ToChat.Select(delivery => delivery.Address));
        Assert.Equal(3, logs.Count(log => log.Level == LogLevel.Error));
        Assert.DoesNotContain(logs, log => log.Message.Contains("hook.test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        using var source = new CancellationTokenSource();
        await using var provider = Build(new NotificationGroup(["u1", "u2"], [new("Chat", "a")]));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetRequiredService<INotificationPublisher>().PublishToGroupAsync(
            "ops",
            async (_, ct) =>
            {
                await source.CancelAsync();
                ct.ThrowIfCancellationRequested();
                return new NotificationInputDto { Title = "n" };
            },
            ct: source.Token));

        Assert.Empty(_store.Saved);
        Assert.Empty(_chat.ToChat);
    }

    [Fact]
    public async Task Publishing_to_a_group_without_a_resolver_fails()
    {
        await using var provider = Build(group: null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetRequiredService<INotificationPublisher>()
            .PublishToGroupAsync("ops", (_, _) => Task.FromResult(new NotificationInputDto { Title = "n" })));

        Assert.Contains(nameof(INotificationGroupResolver), error.Message, StringComparison.Ordinal);
    }

    /// <summary>级别跟随类型：历史、渠道与外部群拿到的是同一个级别。</summary>
    [Theory]
    [InlineData("OpsAlertCritical", NotificationUrgency.Urgent)]
    [InlineData("Unregistered", NotificationUrgency.Normal)]
    public async Task Notifications_carry_the_urgency_of_their_type(string type, NotificationUrgency expected)
    {
        await PublishAsync(new NotificationGroup(["u1"], [new("Chat", "a")]), type: type);

        Assert.Equal(expected, Assert.Single(_store.Saved).Notification.Urgency);
        Assert.Equal(expected, Assert.Single(_chat.ToUser).Notification.Urgency);
        Assert.Equal(expected, Assert.Single(_chat.ToChat).Notification.Urgency);
    }

    /// <summary>前端按字符串判断级别：宿主没有配置枚举转换器时也不能变成数字。</summary>
    [Theory]
    [InlineData(NotificationUrgency.Normal, "normal")]
    [InlineData(NotificationUrgency.Urgent, "urgent")]
    public void Urgency_is_written_as_a_lowercase_string(NotificationUrgency urgency, string expected)
    {
        var json = JsonSerializer.SerializeToElement(
            new NotificationOutputDto { Id = "n1", CreationTime = DateTime.UtcNow, Urgency = urgency });

        Assert.Equal(expected, json.GetProperty(nameof(NotificationOutputDto.Urgency)).GetString());
        Assert.Equal(urgency, JsonSerializer.Deserialize<NotificationUrgency>($"\"{expected}\""));
    }

    private async Task<IReadOnlyList<FakeLogRecord>> PublishAsync(
        NotificationGroup group,
        NotificationGroupTargets targets = NotificationGroupTargets.All,
        string type = NotificationInputDto.DefaultType)
    {
        await using var provider = Build(group);
        await provider.GetRequiredService<INotificationPublisher>().PublishToGroupAsync(
            "ops",
            (userId, _) =>
            {
                _rendered.Add(userId);
                return Task.FromResult(new NotificationInputDto { Title = $"for {userId ?? "chats"}", Type = type });
            },
            targets);
        return provider.GetFakeLogCollector().GetSnapshot();
    }

    private ServiceProvider Build(NotificationGroup? group)
    {
        var services = new ServiceCollection()
            .AddFakeLogging()
            .AddSingleton<IClock>(new FakeClock())
            .AddSingleton<INotificationStore>(_store)
            .AddSingleton<INotificationChannel>(_chat)
            .AddNotifications(options => options.Types.Add(new NotificationTypeDefinition("OpsAlertCritical", NotificationUrgency.Urgent)));
        if (group is not null)
        {
            services.AddSingleton<INotificationGroupResolver>(new FixedGroupResolver(group));
        }

        return services.BuildServiceProvider();
    }

    private sealed class FixedGroupResolver(NotificationGroup group) : INotificationGroupResolver
    {
        public Task<NotificationGroup> ResolveAsync(string groupKey, CancellationToken ct = default) => Task.FromResult(group);
    }

    private sealed class RecordingChatChannel : INotificationChannel, INotificationChatChannel
    {
        public string Name => "Chat";

        public HashSet<string> FailingAddresses { get; } = [];

        public List<(string UserId, NotificationOutputDto Notification)> ToUser { get; } = [];

        public List<(string Address, NotificationOutputDto Notification)> ToChat { get; } = [];

        public Task DeliverAsync(string userId, NotificationOutputDto notification, CancellationToken ct = default)
        {
            ToUser.Add((userId, notification));
            return Task.CompletedTask;
        }

        public Task DeliverToChatAsync(string address, NotificationOutputDto notification, CancellationToken ct = default)
        {
            if (FailingAddresses.Contains(address))
            {
                throw new InvalidOperationException("The chat is unavailable.");
            }

            ToChat.Add((address, notification));
            return Task.CompletedTask;
        }
    }
}
