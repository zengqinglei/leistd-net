using Leistd.Notifications.Dtos;
using Leistd.Notifications.Filters;
using Leistd.Notifications.Settings.Options;
using Leistd.Settings.Definitions;
using Leistd.Settings.Resolution;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Settings.Filters;

// 依次判断必达、渠道总开关、分类选择。读收件人自己的生效值（发布方往往是别人或后台任务）；
// 没有定义对应设置或值解析不了时视为开启。
internal sealed class SettingsNotificationDeliveryFilter(
    ISettingProvider settingProvider,
    ISettingDefinitionManager definitionManager,
    IOptions<NotificationPreferenceOptions> options) : INotificationDeliveryFilter
{
    public async Task<bool> ShouldDeliverAsync(
        string userId,
        NotificationOutputDto notification,
        string channel,
        CancellationToken ct = default)
    {
        var preferences = options.Value;
        if (preferences.MandatoryDeliveries.Contains(new NotificationDelivery(notification.Type, channel)))
        {
            return true;
        }

        return await IsEnabledAsync(preferences.ChannelSettingNameOf(channel), userId, ct)
               && await IsEnabledAsync(preferences.SettingNameOf(notification.Type, channel), userId, ct);
    }

    private async Task<bool> IsEnabledAsync(string settingName, string userId, CancellationToken ct)
    {
        if (definitionManager.GetOrNull(settingName) is null)
        {
            return true;
        }

        var value = await settingProvider.GetOrNullForUserAsync(settingName, userId, ct);
        return !bool.TryParse(value, out var enabled) || enabled;
    }
}
