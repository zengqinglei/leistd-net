using Leistd.ExceptionHandling;
using Leistd.Webhooks.Definitions;
using Leistd.Webhooks.Delivery;
using Leistd.Webhooks.Dtos;
using Leistd.Webhooks.EntityFrameworkCore.Entities;
using Leistd.Webhooks.Errors;
using Leistd.Webhooks.Events;
using Leistd.Webhooks.Management;
using Leistd.Webhooks.Publishing;
using Leistd.Webhooks.Stores;
using Leistd.Webhooks.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Leistd.Webhooks.Tests.EntityFrameworkCore;

/// <summary>同一宿主内的平台与接收方隔离。</summary>
public sealed class WebhookRecipientScopeTests : IAsyncLifetime
{
    private WebhookTestHost _host = null!;
    private string? _recipient;

    public async Task InitializeAsync()
        => _host = await WebhookTestHost.CreateAsync(services =>
            services.AddScoped<IWebhookRecipientScope>(_ => new Scope(_recipient)));

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Targeted_and_platform_events_only_match_their_own_subscriptions()
    {
        var platform = await CreateAsync(null, WebhookDefinition.AllEventTypes);
        var a = await CreateAsync("A");
        await CreateAsync("B");

        await PublishAsync("A");
        Assert.Equal(a, Assert.Single(await _host.DeliveriesAsync()).SubscriptionId);
        Assert.Equal("A", (await _host.ReadAsync(db => db.Set<WebhookEvent>().SingleAsync())).Recipient);

        await CreateAsync("A", WebhookDefinition.AllEventTypes);
        await _host.PublishAsync(null);
        var deliveries = await _host.DeliveriesAsync();
        Assert.Equal(2, deliveries.Count);
        Assert.Contains(deliveries, x => x.SubscriptionId == platform);
    }

    [Fact]
    public async Task A_blank_recipient_is_rejected_before_recording_the_event()
    {
        await CreateAsync(null);
        await Assert.ThrowsAsync<ArgumentException>(() => PublishAsync(" "));
        Assert.Empty(await _host.DeliveriesAsync());
        Assert.Equal(0, await _host.ReadAsync(db => db.Set<WebhookEvent>().CountAsync()));
    }

    [Fact]
    public async Task An_empty_or_foreign_candidate_set_records_only_the_event()
    {
        await CreateAsync("A");
        var b = await CreateAsync("B");

        await PublishAsync("A", [b]);
        await PublishAsync("A", []);

        Assert.Empty(await _host.DeliveriesAsync());
        Assert.Equal(2, await _host.ReadAsync(db => db.Set<WebhookEvent>().CountAsync(x => x.Recipient == "A")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabling_or_deleting_a_subscription_stops_automatic_and_manual_retries(bool delete)
    {
        var a = await CreateAsync("A");
        _host.Sender.Enqueue(ScriptedWebhookSender.Status(500));
        await PublishAsync("A");
        await _host.Queue.RunAllAsync(_host.Services);
        var pending = Assert.Single(await _host.DeliveriesAsync());
        Assert.Equal(WebhookDeliveryStatus.Pending, pending.Status);

        if (delete)
        {
            await _host.ManageAsync(null, service => service.DeleteSubscriptionAsync(a));
            Assert.Empty(await _host.DeliveriesAsync());
        }
        else
        {
            await _host.ManageAsync(null, service => service.DisableSubscriptionAsync(a));
            Assert.Equal(WebhookDeliveryStatus.Failed, Assert.Single(await _host.DeliveriesAsync()).Status);
        }

        var error = await Assert.ThrowsAsync<BusinessException>(
            () => _host.ManageAsync(null, service => service.RetryDeliveryAsync(pending.Id)));
        Assert.Equal(delete ? WebhookErrorCodes.DeliveryNotFound : WebhookErrorCodes.SubscriptionDisabled, error.Code);
        _host.Clock.Advance(TimeSpan.FromMinutes(1));
        await _host.RunDispatchAsync();
        Assert.Single(_host.Sender.Sent);
    }

    [Fact]
    public async Task Management_and_statistics_exclude_other_recipients()
    {
        var a = await CreateAsync("A");
        var delivery = await _host.ManageAsync(null, service => service.SendTestEventAsync(a));
        var disabled = await CreateAsync("A");
        await _host.ManageAsync(null, service => service.DisableSubscriptionAsync(disabled));

        var b = await CreateAsync("B");
        await _host.ManageAsync(null, async service =>
        {
            Assert.Equal(b, Assert.Single((await service.GetSubscriptionsAsync(new())).Items).Id);
            Assert.Empty((await service.GetDeliveriesAsync(new())).Items);
            await AssertMissingAsync(() => service.GetSubscriptionAsync(a), WebhookErrorCodes.SubscriptionNotFound);
            await AssertMissingAsync(() => service.UpdateSubscriptionAsync(a, Update()), WebhookErrorCodes.SubscriptionNotFound);
            await AssertMissingAsync(() => service.SendTestEventAsync(a), WebhookErrorCodes.SubscriptionNotFound);
            await AssertMissingAsync(() => service.GetDeliveryAsync(delivery.Id), WebhookErrorCodes.DeliveryNotFound);
            await AssertMissingAsync(() => service.RetryDeliveryAsync(delivery.Id), WebhookErrorCodes.DeliveryNotFound);
        });

        await _host.InTenantAsync(null, async (provider, _) =>
        {
            var reader = provider.GetRequiredService<IWebhookDeliveryReader>();
            var counts = await reader.CountByBucketsAsync([_host.Now, _host.Now.AddDays(1)]);
            Assert.Equal(0, Assert.Single(counts).Total);
            Assert.Equal(new WebhookDeliverySnapshot(0, 0), await reader.GetSnapshotAsync());
        });
    }

    [Fact]
    public async Task Creation_fixes_the_recipient_for_updates_and_test_events()
    {
        var a = await CreateAsync("A");
        await _host.ManageAsync(null, service => service.UpdateSubscriptionAsync(a, Update()));
        await _host.ManageAsync(null, service => service.SendTestEventAsync(a));

        Assert.Equal("A", (await _host.SubscriptionAsync(a)).Recipient);
        Assert.Equal("A", (await _host.ReadAsync(db => db.Set<WebhookEvent>().SingleAsync())).Recipient);
        Assert.All(_host.Events.Published, change => Assert.Equal("A", Assert.IsType<WebhookSubscriptionChangedEvent>(change).Recipient));
    }

    private async Task<Guid> CreateAsync(string? recipient, string type = WebhookTestHost.OrderPaid)
    {
        _recipient = recipient;
        var result = await _host.ManageAsync(null, service => service.CreateSubscriptionAsync(new()
        {
            Name = recipient ?? "platform",
            Url = "https://receiver.example/hook",
            EventTypes = [type]
        }));
        return result.Subscription.Id;
    }

    private Task PublishAsync(string recipient, IReadOnlyCollection<Guid>? candidates = null)
        => _host.InTenantAsync(null, (provider, _) => provider.GetRequiredService<IWebhookPublisher>()
            .PublishToRecipientAsync(recipient, WebhookTestHost.OrderPaid, null, candidates));

    private static UpdateWebhookSubscriptionInputDto Update() => new()
    {
        Name = "updated",
        Url = "https://receiver.example/updated",
        EventTypes = [WebhookTestHost.OrderPaid]
    };

    private static async Task AssertMissingAsync(Func<Task> action, string code)
        => Assert.Equal(code, (await Assert.ThrowsAsync<BusinessException>(action)).Code);

    private sealed record Scope(string? Recipient) : IWebhookRecipientScope;
}
