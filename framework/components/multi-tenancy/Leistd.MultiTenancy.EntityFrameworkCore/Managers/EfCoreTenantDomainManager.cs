using Leistd.ExceptionHandling;
using Leistd.UnitOfWork.EntityFrameworkCore.Database;
using Microsoft.EntityFrameworkCore;
using Leistd.MultiTenancy.EntityFrameworkCore.Entities;
using Leistd.MultiTenancy.Errors;
using Leistd.MultiTenancy.Exceptions;
using Leistd.MultiTenancy.Stores;

namespace Leistd.MultiTenancy.EntityFrameworkCore.Managers;

/// <summary>使用 EF Core 维护租户域名。</summary>
/// <remarks>管理器自行 SaveChanges；在外层事务型工作单元内调用时仅表现为提前刷写，失败随事务整体回滚。</remarks>
public class EfCoreTenantDomainManager<TDbContext>(IDbContextProvider<TDbContext> dbContextProvider) : ITenantDomainManager
    where TDbContext : DbContext
{
    /// <inheritdoc />
    public async Task ReplaceAsync(
        Guid tenantId,
        TenantDomainKind kind,
        IEnumerable<string> names,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        var desired = Normalize(kind, names);
        var dbContext = await dbContextProvider.GetDbContextAsync(cancellationToken);
        var domains = dbContext.Set<TenantDomainRecord>();

        if (kind == TenantDomainKind.SiteHost && desired.Count > 0)
        {
            await EnsureSiteHostsNotTakenAsync(dbContext, tenantId, desired, cancellationToken);
        }

        var existing = await domains
            .Where(d => d.TenantId == tenantId && d.Kind == kind)
            .ToListAsync(cancellationToken);

        // 只增删差集：同名行先删后插会在同一次保存里撞 (TenantId, Kind, Name) 唯一索引
        domains.RemoveRange(existing.Where(d => !desired.Contains(d.Name)));
        domains.AddRange(desired
            .Where(name => existing.All(d => d.Name != name))
            .Select(name => new TenantDomainRecord { TenantId = tenantId, Kind = kind, Name = name }));

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (kind == TenantDomainKind.SiteHost)
        {
            // 并发登记同一站点域名时唯一索引兜底；复查确认是被他租户占用，其他约束错误原样上抛
            await EnsureSiteHostsNotTakenAsync(dbContext, tenantId, desired, cancellationToken);
            throw;
        }
    }

    private static List<string> Normalize(TenantDomainKind kind, IEnumerable<string> names)
    {
        List<string> normalized = [];
        foreach (var name in names)
        {
            var value = TenantDomainNames.Normalize(name);
            if (value is null)
            {
                var code = kind == TenantDomainKind.SiteHost
                    ? MultiTenancyErrorCodes.SiteHostInvalid
                    : MultiTenancyErrorCodes.LoginEmailDomainInvalid;
                throw new BusinessException(code, $"Tenant {kind} '{name}' is not a valid domain name.")
                    .WithData("Name", name);
            }

            if (!normalized.Contains(value))
            {
                normalized.Add(value);
            }
        }

        return normalized;
    }

    private static async Task EnsureSiteHostsNotTakenAsync(
        TDbContext dbContext,
        Guid tenantId,
        List<string> hosts,
        CancellationToken cancellationToken)
    {
        var taken = await dbContext.Set<TenantDomainRecord>()
            .AsNoTracking()
            .Where(d => d.Kind == TenantDomainKind.SiteHost && d.TenantId != tenantId && hosts.Contains(d.Name))
            .Select(d => d.Name)
            .FirstOrDefaultAsync(cancellationToken);

        if (taken is not null)
        {
            throw new DuplicateTenantSiteHostException(taken);
        }
    }
}
