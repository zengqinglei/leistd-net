using Leistd.Notifications.Publishing;

namespace Leistd.Notifications.Groups;

/// <summary>把组标识解析成成员与关联的外部群，由宿主按自己的业务实现。</summary>
/// <remarks>只有使用 <see cref="INotificationPublisher.PublishToGroupAsync"/> 时才需要注册。</remarks>
public interface INotificationGroupResolver
{
    /// <summary>返回组的成员与外部群；抛出的异常让本次发布失败。</summary>
    /// <param name="groupKey">业务定义的组标识，框架不解释。</param>
    /// <param name="ct">取消令牌。</param>
    Task<NotificationGroup> ResolveAsync(string groupKey, CancellationToken ct = default);
}
