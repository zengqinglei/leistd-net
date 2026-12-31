using Leistd.Notifications.Channels;

namespace Leistd.Notifications.Groups;

/// <summary>组关联的一个外部群。</summary>
/// <param name="Channel">渠道名，见 <see cref="INotificationChatChannel.Name"/>。</param>
/// <param name="Address">群地址，格式由渠道解释。</param>
public sealed record NotificationChat(string Channel, string Address);
