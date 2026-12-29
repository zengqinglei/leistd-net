using Leistd.UnitOfWork.EntityFrameworkCore.Database;
using Microsoft.EntityFrameworkCore;
using Leistd.MultiTenancy.EntityFrameworkCore.Entities;
using Leistd.MultiTenancy.EntityFrameworkCore.Extensions;
using Leistd.MultiTenancy.Stores;

namespace Leistd.MultiTenancy.EntityFrameworkCore.Stores;

/// <summary>使用 EF Core 直接查询租户域名。</summary>
/// <remarks>不缓存，每次一条走索引的查询，复用当前请求的 <typeparamref name="TDbContext"/>。</remarks>
public class EfCoreTenantDomainStore<TDbContext>(IDbContextProvider<TDbContext> dbContextProvider) : ITenantDomainStore
    where TDbContext : DbContext
{
    /// <inheritdoc />
    public async Task<Guid?> FindTenantIdBySiteHostAsync(string normalizedHost, CancellationToken cancellationToken = default)
    {
        var dbContext = await dbContextProvider.GetDbContextAsync(cancellationToken);
        return await dbContext.Set<TenantDomainRecord>()
            .AsNoTracking()
            .Where(d => d.Kind == TenantDomainKind.SiteHost && d.Name == normalizedHost)
            .Select(d => (Guid?)d.TenantId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TenantConfiguration>> FindTenantsByLoginEmailDomainAsync(
        string normalizedDomain,
        CancellationToken cancellationToken = default)
    {
        var dbContext = await dbContextProvider.GetDbContextAsync(cancellationToken);
        var records = await dbContext.Set<TenantDomainRecord>()
            .AsNoTracking()
            .Where(d => d.Kind == TenantDomainKind.LoginEmailDomain && d.Name == normalizedDomain)
            .Join(dbContext.UndeletedTenants().Where(t => t.IsActive), d => d.TenantId, t => t.Id, (_, t) => t)
            .OrderBy(t => t.NormalizedName)
            .ToListAsync(cancellationToken);

        return records.Select(EfCoreTenantStore<TDbContext>.ToConfiguration).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TenantDomain>> GetListAsync(
        IReadOnlyCollection<Guid> tenantIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantIds);
        if (tenantIds.Count == 0)
        {
            return [];
        }

        var dbContext = await dbContextProvider.GetDbContextAsync(cancellationToken);
        return await dbContext.Set<TenantDomainRecord>()
            .AsNoTracking()
            .Where(d => tenantIds.Contains(d.TenantId))
            .OrderBy(d => d.Name)
            .Select(d => new TenantDomain(d.TenantId, d.Kind, d.Name))
            .ToListAsync(cancellationToken);
    }
}
