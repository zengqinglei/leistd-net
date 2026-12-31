using Leistd.Notifications.Dtos;
using Leistd.Notifications.Groups;

namespace Leistd.Notifications.Publishing;

/// <summary>通知发布器：业务发布通知的唯一入口，不感知底层传输。</summary>
/// <remarks>
/// 通知归属用户并持久化历史与已读状态。不需要历史的资源事件推送使用 realtime 组件。
/// </remarks>
public interface INotificationPublisher
{
    /// <summary>推送通知给指定用户，并写入该用户的通知历史。</summary>
    /// <remarks>记录的 ID、创建时刻与未读状态由发布器定案；同一份内容发给多个用户得到多条独立记录。</remarks>
    Task PublishToUserAsync(string userId, NotificationInputDto notification, CancellationToken ct = default);

    /// <summary>推送通知给一个组：成员逐人投递，组关联的外部群每群一条。</summary>
    /// <remarks>
    /// <para>成员去重后各自走 <see cref="PublishToUserAsync"/>；外部群经对应的 <c>INotificationChatChannel</c> 投递，不写历史、不受个人偏好影响。</para>
    /// <para>单个成员或单个群失败只记日志，其余继续；调用方取消照常传播。</para>
    /// </remarks>
    /// <param name="groupKey">业务定义的组标识，由 <see cref="INotificationGroupResolver"/> 解析。</param>
    /// <param name="render">生成内容：为每个成员各调用一次，参数是用户标识；外部群共用一份，参数为 <see langword="null"/>，只发标题与链接，没有外部群时不调用。</param>
    /// <param name="targets">投给成员、外部群或两者。</param>
    /// <param name="ct">取消令牌。</param>
    /// <exception cref="InvalidOperationException">没有注册 <see cref="INotificationGroupResolver"/>。</exception>
    Task PublishToGroupAsync(
        string groupKey,
        Func<string?, CancellationToken, Task<NotificationInputDto>> render,
        NotificationGroupTargets targets = NotificationGroupTargets.All,
        CancellationToken ct = default);
}
