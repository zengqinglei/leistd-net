using Leistd.Notifications.Definitions;

namespace Leistd.Notifications.Options;

/// <summary>通知类型的登记，由宿主在代码里给出，不绑定配置节。</summary>
public sealed class NotificationOptions
{
    /// <summary>宿主的通知类型及其级别。</summary>
    public IList<NotificationTypeDefinition> Types { get; } = [];

    /// <summary>某类通知的级别；未登记的类型为 <see cref="NotificationUrgency.Normal"/>，同名重复登记时取最后一次。</summary>
    /// <param name="type">通知类型。</param>
    public NotificationUrgency UrgencyOf(string type)
        => Types.LastOrDefault(definition => definition.Name == type)?.Urgency ?? NotificationUrgency.Normal;
}
