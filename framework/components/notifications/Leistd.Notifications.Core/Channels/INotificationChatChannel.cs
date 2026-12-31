using Leistd.Notifications.Dtos;
using Leistd.Notifications.Publishing;

namespace Leistd.Notifications.Channels;

/// <summary>渠道的可选能力：把通知投递到外部群。</summary>
/// <remarks>
/// 由同时实现它的 <see cref="INotificationChannel"/> 提供，不单独注册；
/// <see cref="INotificationPublisher.PublishToGroupAsync"/> 按 <see cref="Name"/> 找到对应的渠道。
/// </remarks>
public interface INotificationChatChannel
{
    /// <summary>渠道名，与该渠道的 <see cref="INotificationChannel.Name"/> 相同。</summary>
    string Name { get; }

    /// <summary>把通知投递到一个外部群；失败直接抛出，由发布器记录并隔离。</summary>
    /// <remarks>群里的人不一定有权看详情：只发标题与链接，不发 <see cref="NotificationInputDto.Content"/>。</remarks>
    /// <param name="address">群地址，格式由渠道定义。</param>
    /// <param name="notification">已定案的通知；每个群的 <c>Id</c> 不同，可作防重标识，不对应任何通知历史。</param>
    /// <param name="ct">取消令牌。</param>
    Task DeliverToChatAsync(string address, NotificationOutputDto notification, CancellationToken ct = default);
}
