#if (OpenIddictServer)
using CompanyName.ProjectName.Application.Auth.Dtos;
using CompanyName.ProjectName.Application.Auth.TwoFactor;
using CompanyName.ProjectName.Domain.Users.Repositories;
using Leistd.Ddd.Application.AppServices;
using Leistd.MultiTenancy.Context;
using Leistd.MultiTenancy.Exceptions;
#if (IncludeMultiTenancy)
using Leistd.MultiTenancy.Stores;
#endif
using Leistd.UnitOfWork;

namespace CompanyName.ProjectName.Application.Auth.AppServices;

/// <inheritdoc cref="ISecondFactorStatusAppService"/>
internal sealed class SecondFactorStatusAppService(
    ICurrentTenant currentTenant,
#if (IncludeMultiTenancy)
    ITenantStore tenantStore,
#endif
    IUnitOfWorkManager unitOfWorkManager,
    IUserRepository userRepository,
    TwoFactorMethodResolver twoFactorMethods) : BaseAppService, ISecondFactorStatusAppService
{
    public async Task<bool> HasSecondFactorAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (await userRepository.GetByIdAsync(userId, cancellationToken) is not { } user)
        {
            return false;
        }

        var methods = await twoFactorMethods.ResolveForSignInAsync(user, false, cancellationToken);
        return methods.RequiresSecondStep || methods.Refusal is not null;
    }

    public async Task<SecondFactorStatusOutputDto> GetForTenantUserAsync(
        string tenant, Guid userId, CancellationToken cancellationToken = default)
    {
        Guid? tenantId;
        string? tenantName = null;
        if (string.Equals(tenant, "host", StringComparison.Ordinal))
        {
            tenantId = null;
        }
#if (IncludeMultiTenancy)
        else if (Guid.TryParse(tenant, out var id)
                 && await tenantStore.FindAsync(id, cancellationToken) is { IsActive: true } record)
        {
            tenantId = id;
            tenantName = record.Name;
        }
#endif
        else
        {
            throw new TenantNotFoundException(tenant);
        }

        // 在目标租户内新开工作单元，使用该租户的路由及数据过滤器
        using var tenantScope = currentTenant.Change(tenantId, tenantName);
        using var unitOfWork = unitOfWorkManager.Begin(requiresNew: true);
        return new SecondFactorStatusOutputDto { HasSecondFactor = await HasSecondFactorAsync(userId, cancellationToken) };
    }
}
#endif
