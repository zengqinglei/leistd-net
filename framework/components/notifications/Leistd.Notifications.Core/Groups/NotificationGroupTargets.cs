namespace Leistd.Notifications.Groups;

/// <summary>发给组时投给哪些目标。</summary>
[Flags]
public enum NotificationGroupTargets
{
    /// <summary>组成员：逐人投递，写各自的通知历史，按各自的偏好过滤。</summary>
    Members = 1,

    /// <summary>组关联的外部群：每群一条，不写历史，不受个人偏好影响。</summary>
    Chats = 2,

    /// <summary>成员与外部群。</summary>
    All = Members | Chats
}
