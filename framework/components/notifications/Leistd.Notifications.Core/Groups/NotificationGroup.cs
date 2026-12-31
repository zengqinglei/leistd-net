namespace Leistd.Notifications.Groups;

/// <summary>组的解析结果。</summary>
/// <param name="MemberUserIds">成员的用户标识；重复的只投一次。</param>
/// <param name="Chats">组关联的外部群；没有时为空集合。</param>
public sealed record NotificationGroup(
    IReadOnlyCollection<string> MemberUserIds,
    IReadOnlyCollection<NotificationChat> Chats);
