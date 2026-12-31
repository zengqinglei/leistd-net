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

    /// <summary>收件人可以选择的外部渠道；站内固定存在，不登记。</summary>
    public IList<NotificationChannelPreference> Channels { get; } = [];

    /// <summary>通知设置在设置页所属的分组；<see langword="null"/>（默认）表示不定义任何设置。</summary>
    /// <remarks>
    /// <para>设置后，每个必达组合定义为名为 <see cref="SettingNameOf"/> 的用户级只读布尔设置（默认 <c>true</c>、对客户端可见、归入该分组），
    /// 设置页显示为锁定开启，写入与清除被拒绝。</para>
    /// <para>还登记了通知类型（<c>NotificationOptions.Types</c>）时，为每个“类型 + 渠道”定义用户级布尔设置：站内默认开，
    /// 外部渠道只有紧急类型默认开；并为 <see cref="Channels"/> 里的每个渠道定义总开关 <see cref="ChannelSettingNameOf"/>。</para>
    /// <para>设置后宿主不能再自行定义同名设置，否则首次解析设置定义时抛出 <see cref="InvalidOperationException"/>。</para>
    /// </remarks>
    public string? SettingGroup { get; set; }

    /// <summary>某类通知经某渠道的偏好设置名。</summary>
    /// <param name="type">通知类型。</param>
    /// <param name="channel">渠道名。</param>
    public string SettingNameOf(string type, string channel) => $"{SettingNamePrefix}.{type}.{channel}";

    /// <summary>某个外部渠道的总开关设置名；关闭后该渠道只投必达组合，各类型的选择保留。</summary>
    /// <param name="channel">渠道名。</param>
    public string ChannelSettingNameOf(string channel) => $"{SettingNamePrefix}.Channels.{channel}";
}

/// <summary>收件人可以选择的一个外部渠道。</summary>
/// <param name="Name">渠道名，见 <c>INotificationChannel.Name</c>。</param>
/// <param name="EnabledByDefault">总开关的默认值。</param>
public sealed record NotificationChannelPreference(string Name, bool EnabledByDefault = true);

/// <summary>一种投递组合。</summary>
/// <param name="Type">通知类型。</param>
/// <param name="Channel">渠道名。</param>
public sealed record NotificationDelivery(string Type, string Channel);
