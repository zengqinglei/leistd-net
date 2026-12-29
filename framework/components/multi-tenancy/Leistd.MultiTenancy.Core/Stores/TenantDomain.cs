namespace Leistd.MultiTenancy.Stores;

/// <summary>租户登记的一条域名。</summary>
/// <param name="TenantId">租户标识。</param>
/// <param name="Kind">域名种类。</param>
/// <param name="Name">经 <see cref="TenantDomainNames.Normalize"/> 规范化后的域名。</param>
public sealed record TenantDomain(Guid TenantId, TenantDomainKind Kind, string Name);
