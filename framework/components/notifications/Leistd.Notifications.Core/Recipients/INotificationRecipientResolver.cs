namespace Leistd.Notifications.Recipients;

/// <summary>把通知收件人解析成外发渠道的投递地址，由宿主按自己的用户模型实现；各外发渠道共用一个实现。</summary>
public interface INotificationRecipientResolver
{
    /// <summary>返回收件人在该渠道的地址；没有时返回 <see langword="null"/>，这一次不经该渠道投递。</summary>
    /// <remarks>邮件为已验证的邮箱，Lark 为工作邮箱，Teams 为微软账号的对象标识（oid）；不认识的渠道返回 <see langword="null"/>。</remarks>
    /// <param name="userId">收件人。</param>
    /// <param name="channel">渠道名。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> ResolveAsync(string userId, string channel, CancellationToken ct = default);
}
