namespace Leistd.Notifications.Settings.Options;

/// <summary>通知偏好：按 <c>{前缀}.{通知类型}.{渠道名}</c> 的用户级布尔设置决定是否投递。</summary>
public sealed class NotificationPreferenceOptions
{
    /// <summary>默认的设置名前缀。</summary>
    public const string DefaultSettingNamePrefix = "Notifications";

    /// <summary>设置名前缀，默认 <see cref="DefaultSettingNamePrefix"/>。</summary>
    public string SettingNamePrefix { get; set; } = DefaultSettingNamePrefix;

    /// <summary>必达组合：这些“类型 + 渠道”不受偏好影响，总是投递（如安全提醒的站内通知）。</summary>
    public IList<NotificationDelivery> MandatoryDeliveries { get; } = [];

    /// <summary>必达组合在设置页所属的分组；<see langword="null"/>（默认）表示不为必达组合定义设置。</summary>
    /// <remarks>
    /// <para>设置后，每个必达组合定义为名为 <see cref="SettingNameOf"/> 的用户级只读布尔设置（默认 <c>true</c>、对客户端可见、归入该分组），
    /// 设置页显示为锁定开启，写入与清除被拒绝。</para>
    /// <para>设置后宿主不能再自行定义同名设置，否则首次解析设置定义时抛出 <see cref="InvalidOperationException"/>。</para>
    /// </remarks>
    public string? SettingGroup { get; set; }

    /// <summary>某类通知经某渠道的偏好设置名。</summary>
    /// <param name="type">通知类型。</param>
    /// <param name="channel">渠道名。</param>
    public string SettingNameOf(string type, string channel) => $"{SettingNamePrefix}.{type}.{channel}";
}

/// <summary>一种投递组合。</summary>
/// <param name="Type">通知类型。</param>
/// <param name="Channel">渠道名。</param>
public sealed record NotificationDelivery(string Type, string Channel);
