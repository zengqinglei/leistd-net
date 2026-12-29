using Leistd.MultiTenancy.ConnectionStrings;

namespace Leistd.MultiTenancy.EntityFrameworkCore.Stores;

// 一个租户登记的连接只有几条，取完整登记后按前缀筛，不另写查询
internal sealed class LocalTenantConnectionNameDirectory(ITenantConnectionDirectory directory) : ITenantConnectionNameDirectory
{
    public async Task<IReadOnlyList<string>?> GetNamesAsync(Guid tenantId, string prefix, CancellationToken cancellationToken = default)
    {
        var normalized = TenantConnectionNames.Normalize(prefix);
        var entries = await directory.ListAsync(tenantId, cancellationToken);
        return entries is null ? null : TenantConnectionNames.StartingWith(entries, normalized);
    }
}
