namespace Leistd.MultiTenancy.ConnectionStrings;

/// <summary>按前缀列出某个租户已登记的连接名，供一个租户登记多条同类连接的服务使用。</summary>
/// <remarks>
/// <para>只回名字，不含连接串；要连库仍按名字走正常解析链。前缀必填：资源服务只问自己约定的那一类名字，
/// 不借此列出租户在其他服务的连接。管理面的完整清单用 <see cref="ITenantConnectionDirectory"/>。</para>
/// <para>本地形态读控制库；远端形态回源控制面的机器端点，与按名读取同属读路由权限，不缓存。</para>
/// </remarks>
public interface ITenantConnectionNameDirectory
{
    /// <summary>按升序列出以 <paramref name="prefix"/> 开头的连接名；租户不存在或已删除时返回 <see langword="null"/>。</summary>
    /// <remarks>空列表表示该租户没有登记这一类连接。</remarks>
    /// <param name="tenantId">租户标识。</param>
    /// <param name="prefix">连接名前缀，非空、大小写不敏感，允许的字符与连接名相同。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="ArgumentException"><paramref name="prefix"/> 为空或含连接名不允许的字符。</exception>
    Task<IReadOnlyList<string>?> GetNamesAsync(Guid tenantId, string prefix, CancellationToken cancellationToken = default);
}
