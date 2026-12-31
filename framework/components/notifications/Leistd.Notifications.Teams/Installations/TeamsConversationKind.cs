namespace Leistd.Notifications.Teams.Installations;

/// <summary>应用安装到的会话类型。</summary>
public enum TeamsConversationKind
{
    /// <summary>与个人的单聊。</summary>
    Personal,

    /// <summary>群聊。</summary>
    GroupChat,

    /// <summary>团队的频道。</summary>
    Channel
}
