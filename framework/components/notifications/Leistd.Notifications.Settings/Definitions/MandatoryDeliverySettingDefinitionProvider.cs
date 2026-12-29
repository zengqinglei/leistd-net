using Leistd.Notifications.Settings.Options;
using Leistd.Settings.Definitions;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Settings.Definitions;

// 配置了 SettingGroup 时，把每个必达组合定义成用户级只读布尔设置，设置页据此显示为锁定开启；
// 未配置时不定义任何设置，宿主自行定义同名设置的既有用法不受影响
internal sealed class MandatoryDeliverySettingDefinitionProvider(
    IOptions<NotificationPreferenceOptions> options) : ISettingDefinitionProvider
{
    public void Define(ISettingDefinitionContext context)
    {
        var preferences = options.Value;
        if (preferences.SettingGroup is not { } group)
        {
            return;
        }

        foreach (var delivery in preferences.MandatoryDeliveries.Distinct())
        {
            var definition = context.Add(
                preferences.SettingNameOf(delivery.Type, delivery.Channel),
                defaultValue: "true",
                scopes: SettingScopes.User,
                displayName: $"{delivery.Type} notifications ({delivery.Channel})",
                group: group);
            definition.IsVisibleToClients = true;
            definition.AsBoolean().AsReadOnly();
        }
    }
}
