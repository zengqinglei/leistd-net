namespace Leistd.MultiTenancy.Stores;

/// <summary>按域名查找租户，并读取租户登记的域名。</summary>
/// <remarks>
/// 可选能力：EF 实现随 <c>AddMultiTenancyEfCore&lt;TDbContext&gt;()</c> 注册；自定义存储的宿主不注册时，
/// 站点域名解析跳过、邮箱域名发现返回空列表、管理输出的两组域名为空。
/// 与 <see cref="ITenantStore"/> 一样不缓存，停用与移除提交即生效。
/// 入参须是 <see cref="TenantDomainNames.Normalize"/> 的结果。
/// </remarks>
public interface ITenantDomainStore
{
    /// <summary>按站点域名查找登记它的租户 Id；未登记返回 <see langword="null"/>。</summary>
    /// <remarks>不过滤停用租户，停用由解析后的租户校验统一拒绝。</remarks>
    Task<Guid?> FindTenantIdBySiteHostAsync(string normalizedHost, CancellationToken cancellationToken = default);

    /// <summary>按登录邮箱域名查找登记它的启用、未删除租户，按归一化名称排序。</summary>
    Task<IReadOnlyList<TenantConfiguration>> FindTenantsByLoginEmailDomainAsync(
        string normalizedDomain,
        CancellationToken cancellationToken = default);

    /// <summary>批量读取租户登记的两类域名。</summary>
    Task<IReadOnlyList<TenantDomain>> GetListAsync(
        IReadOnlyCollection<Guid> tenantIds,
        CancellationToken cancellationToken = default);
}
