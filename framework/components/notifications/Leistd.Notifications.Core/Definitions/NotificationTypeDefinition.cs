namespace Leistd.Notifications.Definitions;

/// <summary>宿主登记的一种通知类型。</summary>
/// <param name="Name">类型名，与 <c>NotificationInputDto.Type</c> 一致；须稳定，它写入通知历史并拼进偏好设置名。</param>
/// <param name="Urgency">该类型的级别，不能为单条通知另行指定。</param>
public sealed record NotificationTypeDefinition(string Name, NotificationUrgency Urgency = NotificationUrgency.Normal);
