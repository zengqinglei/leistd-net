using Leistd.MultiTenancy.Stores;

namespace Leistd.MultiTenancy.EntityFrameworkCore.Entities;

/// <summary>表示租户登记的一条域名。</summary>
/// <remarks>
/// 不带审计、启停与软删除：移除即删行，租户软删除时随同一次保存删除。
/// 写入统一通过 <see cref="ITenantDomainManager"/>，它负责规范化、去重与站点域名唯一性。
/// </remarks>
public class TenantDomainRecord
{
    /// <summary>记录标识。</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>租户 Id，同时是 <see cref="TenantRecord"/> 外键。</summary>
    public Guid TenantId { get; set; }

    /// <summary>域名种类，按整数落库。</summary>
    public TenantDomainKind Kind { get; set; }

    /// <summary>经 <see cref="TenantDomainNames.Normalize"/> 规范化后的域名。</summary>
    public string Name { get; set; } = string.Empty;
}
