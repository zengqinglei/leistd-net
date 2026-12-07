using Leistd.Notifications.Channels;
using Leistd.Notifications.Settings;
using Leistd.Notifications.Settings.Options;
using Leistd.Settings;
using Leistd.Settings.Definitions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Leistd.Notifications.Tests.Settings;

/// <summary>配置了设置分组时，每个必达组合定义为一条用户级只读布尔设置；未配置时不定义，宿主同名设置照旧可用。</summary>
public sealed class MandatoryDeliverySettingTests
{
    private static readonly NotificationDelivery SecurityInApp = new("Security", INotificationChannel.InAppName);

    [Fact]
    public void Each_mandatory_delivery_is_defined_once_as_a_read_only_setting_in_the_group()
    {
        var services = new ServiceCollection()
            .AddSettingsCore()
            .AddNotificationPreferences(o =>
            {
                o.SettingGroup = "Notifications";
                o.MandatoryDeliveries.Add(SecurityInApp);
            })
            // 重复注册与重复登记同一组合都不会重复定义
            .AddNotificationPreferences(o => o.MandatoryDeliveries.Add(SecurityInApp));

        var definitions = Definitions(services);

        var definition = Assert.Single(definitions.GetAll());
        Assert.Equal("Notifications.Security.InApp", definition.Name);
        Assert.Equal(
            ("true", SettingScopes.User, "Notifications", SettingValueType.Boolean),
            (definition.DefaultValue, definition.Scopes, definition.Group, definition.ValueType));
        Assert.True(definition.IsReadOnly && definition.IsVisibleToClients);
        Assert.Equal("Security notifications (InApp)", definition.DisplayName);
    }

    [Fact]
    public void Without_a_group_no_setting_is_defined()
    {
        var services = new ServiceCollection()
            .AddSettingsCore()
            .AddNotificationPreferences(o => o.MandatoryDeliveries.Add(SecurityInApp));

        Assert.Empty(Definitions(services).GetAll());
    }

    // 配置分组即由组件定义这项设置；宿主再定义同名设置在首次解析定义时失败，而不是静默以哪一份为准
    [Fact]
    public void A_host_definition_with_the_same_name_fails_once_a_group_is_configured()
    {
        var services = new ServiceCollection()
            .AddSettingsCore()
            .AddSingleton<ISettingDefinitionProvider, HostDefinitions>()
            .AddNotificationPreferences(o =>
            {
                o.SettingGroup = "Notifications";
                o.MandatoryDeliveries.Add(SecurityInApp);
            });

        var error = Assert.Throws<InvalidOperationException>(() => Definitions(services).GetAll());

        Assert.Contains("Notifications.Security.InApp", error.Message, StringComparison.Ordinal);
    }

    private static ISettingDefinitionManager Definitions(IServiceCollection services)
        => services.BuildServiceProvider().GetRequiredService<ISettingDefinitionManager>();

    private sealed class HostDefinitions : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context)
            => context.Add("Notifications.Security.InApp", "true", SettingScopes.User);
    }
}
