using Leistd.Notifications.Channels;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Dtos;
using Leistd.Notifications.Filters;
using Leistd.Notifications.Settings;
using Leistd.Notifications.Settings.Options;
using Leistd.Security.Users;
using Leistd.Settings;
using Leistd.Settings.Definitions;
using Leistd.Settings.Stores;
using Leistd.TestBase.Doubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Leistd.Notifications.Tests.Settings;

/// <summary>登记了类型与渠道时，由组件定义每个组合与每个渠道总开关的设置，并按必达、总开关、分类选择的顺序决定投递。</summary>
public sealed class NotificationPreferenceSettingTests
{
    [Fact]
    public void Every_type_and_channel_gets_a_user_setting_with_a_default_by_urgency()
    {
        var definitions = Build([]).GetRequiredService<ISettingDefinitionManager>().GetAll();

        Assert.Equal(
            [
                ("Notifications.Channels.Email", "true", false),
                ("Notifications.Channels.Lark", "false", false),
                ("Notifications.Security.InApp", "true", true),
                ("Notifications.Security.Email", "true", false),
                ("Notifications.Security.Lark", "true", false),
                ("Notifications.System.InApp", "true", false),
                ("Notifications.System.Email", "false", false),
                ("Notifications.System.Lark", "false", false)
            ],
            definitions.Select(definition => (definition.Name, definition.DefaultValue!, definition.IsReadOnly)));
        Assert.All(definitions, definition => Assert.Equal(
            (SettingScopes.User, "Notifications", SettingValueType.Boolean, true),
            (definition.Scopes, definition.Group, definition.ValueType, definition.IsVisibleToClients)));
    }

    // 没有分组或没有登记类型的宿主沿用自己定义设置的用法，登记渠道不会凭空多出设置
    [Theory]
    [InlineData(null, true)]
    [InlineData("Notifications", false)]
    public void Without_a_group_or_registered_types_nothing_is_defined(string? group, bool registerType)
    {
        var services = new ServiceCollection()
            .AddSettingsCore()
            .AddNotificationPreferences(options =>
            {
                options.SettingGroup = group;
                options.Channels.Add(new NotificationChannelPreference("Email"));
            });
        if (registerType)
        {
            services.AddNotifications(options => options.Types.Add(new NotificationTypeDefinition("System")));
        }

        Assert.Empty(services.BuildServiceProvider().GetRequiredService<ISettingDefinitionManager>().GetAll());
    }

    [Theory]
    // 总开关关闭：外部渠道不投，即使该类型选了它；站内没有总开关，照常投递
    [InlineData("Security", "Email", "Notifications.Channels.Email", "false", false)]
    [InlineData("Security", "InApp", "Notifications.Channels.Email", "false", true)]
    [InlineData("Security", "Lark", null, null, false)]
    [InlineData("Security", "Lark", "Notifications.Channels.Lark", "true", true)]
    // 总开关打开：看分类选择
    [InlineData("Security", "Email", null, null, true)]
    [InlineData("Security", "Email", "Notifications.Security.Email", "false", false)]
    [InlineData("System", "Email", null, null, false)]
    [InlineData("System", "InApp", "Notifications.System.InApp", "false", false)]
    // 必达最先判断：不受总开关与分类选择影响
    [InlineData("Billing", "Email", "Notifications.Channels.Email", "false", true)]
    public async Task Delivery_checks_mandatory_then_the_channel_then_the_type(
        string type, string channel, string? setting, string? value, bool expected)
    {
        using var scope = Build(setting is null ? [] : new() { [setting] = value! }, mandatoryBillingEmail: true).CreateScope();
        var filter = scope.ServiceProvider.GetRequiredService<INotificationDeliveryFilter>();
        var notification = new NotificationOutputDto { Id = "n1", Type = type, CreationTime = DateTime.UtcNow };

        Assert.Equal(expected, await filter.ShouldDeliverAsync("recipient", notification, channel));
    }

    private static ServiceProvider Build(Dictionary<string, string> recipientValues, bool mandatoryBillingEmail = false)
        => new ServiceCollection()
            .AddSettingsCore()
            .AddSingleton<ICurrentUser>(new FakeCurrentUser(Guid.NewGuid()))
            .AddSingleton<ISettingStore>(new RecipientValuesStore(recipientValues))
            .AddNotifications(options =>
            {
                options.Types.Add(new NotificationTypeDefinition("Security", NotificationUrgency.Urgent));
                options.Types.Add(new NotificationTypeDefinition("System"));
            })
            .AddNotificationPreferences(options =>
            {
                options.SettingGroup = "Notifications";
                options.Channels.Add(new NotificationChannelPreference("Email"));
                options.Channels.Add(new NotificationChannelPreference("Lark", EnabledByDefault: false));
                options.MandatoryDeliveries.Add(new NotificationDelivery("Security", INotificationChannel.InAppName));
                if (mandatoryBillingEmail)
                {
                    options.MandatoryDeliveries.Add(new NotificationDelivery("Billing", "Email"));
                }
            })
            .BuildServiceProvider();

    private sealed class RecipientValuesStore(Dictionary<string, string> values) : ISettingStore
    {
        public bool CanAccessHostScope => false;

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(SettingScopes scope, string? userId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(
                scope == SettingScopes.User && userId == "recipient" ? values : new Dictionary<string, string>());

        public Task RemoveAllAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetAsync(string name, string? value, SettingScopes scope, string? userId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
