using Leistd.Notifications.Channels;
using Leistd.Notifications.Definitions;
using Leistd.Notifications.Options;
using Leistd.Notifications.Settings.Options;
using Leistd.Settings.Definitions;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Settings.Definitions;

// 配置了 SettingGroup 时定义通知设置：渠道总开关、每个“类型 + 渠道”组合与必达组合（只读）；
// 未配置时不定义任何设置，宿主自行定义同名设置的既有用法不受影响
internal sealed class NotificationPreferenceSettingDefinitionProvider(
    IOptions<NotificationPreferenceOptions> preferenceOptions,
    IOptions<NotificationOptions> notificationOptions) : ISettingDefinitionProvider
{
    public void Define(ISettingDefinitionContext context)
    {
        var preferences = preferenceOptions.Value;
        var notifications = notificationOptions.Value;
        if (preferences.SettingGroup is not { } group)
        {
            return;
        }

        if (notifications.Types.Count > 0)
        {
            foreach (var channel in preferences.Channels)
            {
                Add(preferences.ChannelSettingNameOf(channel.Name), channel.EnabledByDefault, $"{channel.Name} notifications");
            }
        }

        var channels = preferences.Channels.Select(channel => channel.Name).Prepend(INotificationChannel.InAppName).ToList();
        var selectable = notifications.Types.SelectMany(_ => channels, (type, channel) => new NotificationDelivery(type.Name, channel));
        foreach (var delivery in selectable.Union(preferences.MandatoryDeliveries))
        {
            var mandatory = preferences.MandatoryDeliveries.Contains(delivery);
            var definition = Add(
                preferences.SettingNameOf(delivery.Type, delivery.Channel),
                mandatory
                || delivery.Channel == INotificationChannel.InAppName
                || notifications.UrgencyOf(delivery.Type) == NotificationUrgency.Urgent,
                $"{delivery.Type} notifications ({delivery.Channel})");
            if (mandatory)
            {
                definition.AsReadOnly();
            }
        }

        ISettingDefinition Add(string name, bool enabled, string displayName)
        {
            var definition = context.Add(
                name,
                defaultValue: enabled ? "true" : "false",
                scopes: SettingScopes.User,
                displayName: displayName,
                group: group);
            definition.IsVisibleToClients = true;
            return definition.AsBoolean();
        }
    }
}
