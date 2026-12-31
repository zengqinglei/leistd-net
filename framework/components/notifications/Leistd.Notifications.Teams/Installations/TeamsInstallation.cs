namespace Leistd.Notifications.Teams.Installations;

/// <summary>应用在一个会话里被安装或移除。</summary>
/// <param name="Installed"><see langword="true"/> 为安装，<see langword="false"/> 为移除。</param>
/// <param name="Kind">会话类型。</param>
/// <param name="ConversationId">会话编号；安装到团队时是安装时所选的频道。</param>
/// <param name="ServiceUrl">会话的服务地址，与会话编号一起保存，发送时使用。</param>
/// <param name="TenantId">会话所在的 Microsoft Entra 租户 ID。</param>
/// <param name="Name">显示名：频道为“团队 / 频道”；平台没有给出时为 <see langword="null"/>，单聊与未命名的群聊通常没有。</param>
public sealed record TeamsInstallation(
    bool Installed,
    TeamsConversationKind Kind,
    string ConversationId,
    string ServiceUrl,
    string TenantId,
    string? Name);
