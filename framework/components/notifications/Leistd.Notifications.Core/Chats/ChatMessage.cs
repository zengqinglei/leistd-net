using Leistd.Notifications.Definitions;

namespace Leistd.Notifications.Chats;

/// <summary>发到聊天软件的一条卡片消息：标题、可选正文与一个打开页面的按钮。</summary>
/// <param name="Title">标题。</param>
/// <param name="Text">正文，按纯文本显示；没有时只出标题与按钮。</param>
/// <param name="LinkUrl">按钮打开的绝对 http(s) 地址；没有时不出按钮。</param>
/// <param name="LinkText">按钮文字；没有时为 <c>View details</c>。</param>
/// <param name="Urgency">级别，决定标题的颜色。</param>
public sealed record ChatMessage(
    string Title,
    string? Text = null,
    string? LinkUrl = null,
    string? LinkText = null,
    NotificationUrgency Urgency = NotificationUrgency.Normal)
{
    // 各平台的卡片共用同一个缺省按钮文字
    internal string ButtonText => LinkText ?? "View details";
}
