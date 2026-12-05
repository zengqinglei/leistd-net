using CompanyName.ProjectName.Domain.Users.DomainServices;
#if (LocalIdentity && IncludeMultiTenancy)
using CompanyName.ProjectName.Application.Tenants.Options;
using CompanyName.ProjectName.Application.Tenants.Dtos;
using Leistd.MultiTenancy.Management;
using Leistd.MultiTenancy.Management.Dtos;
#if (TenantWorkspace)
using CompanyName.ProjectName.Application.Tenants.AppServices;
using Leistd.UnitOfWork;
#endif
#endif
#if (LocalIdentity)
#if (OpenIddictServer)
using CompanyName.ProjectName.Application.Auth.OAuth;
using CompanyName.ProjectName.Application.Auth.Options;
#endif
#endif
using CompanyName.ProjectName.Domain.Users.Entities;
#if (LocalIdentity)
using CompanyName.ProjectName.Domain.Users.Constants;
using CompanyName.ProjectName.Application.Users.Options;
using CompanyName.ProjectName.Domain.Users.Repositories;
#endif
using Microsoft.Extensions.Logging;
#if (LocalIdentity)
using Microsoft.Extensions.Options;
#endif
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.Lock.Abstractions;
using Leistd.MultiTenancy.Context;
using Leistd.MultiTenancy.Tenancy;
#if (OpenIddictServer)
using OpenIddict.Abstractions;
#endif

namespace CompanyName.ProjectName.Application.Initialization;

/// <summary>系统初始化器实现。</summary>
public class SystemInitializer(
#if (LocalIdentity)
    IUserRepository userRepository,
#endif
    RoleDomainService roleDomainService,
#if (LocalIdentity)
    UserDomainService userDomainService,
#endif
    IPermissionGrantSeeder permissionGrantSeeder,
    ICurrentTenant currentTenant,
#if (OpenIddictServer)
    IOpenIddictScopeManager scopeManager,
    IOptions<OAuthResourceOptions> oauthOptions,
#endif
#if (LocalIdentity)
    IOptions<DefaultAdminOptions> adminOptions,
#endif
#if (LocalIdentity && IncludeMultiTenancy)
    IOptions<DefaultTenantOptions> defaultTenantOptions,
    ITenantManagementService tenantManagement,
#if (TenantWorkspace)
    ITenantStaffAppService tenantStaff,
    IUnitOfWorkManager unitOfWorkManager,
#endif
#endif
    IDistributedLock distributedLock,
    ILogger<SystemInitializer> logger) : ISystemInitializer
{
    /// <summary>初始化互斥锁的键。</summary>
    /// <remarks>
#if (LocalIdentity)
    /// 公开是为了让集成测试能对同一把锁断言互斥，而不是各写一份字面量。
#else
    /// 启动初始化与 DbMigrator 的管理员引导共用这把锁：两个入口都会首次创建角色，必须互斥。
#endif
    /// </remarks>
    public const string InitializationLockKey = "MyProject:system-initialization";

    /// <remarks>
    /// 初始化在 <see cref="IDistributedLock"/> 内串行执行，避免多实例并发创建角色、用户、
    /// OIDC 客户端或权限授予。多副本部署必须使用跨实例锁实现；单副本可使用内存实现。
    /// <see cref="ILockHandle.LockLost"/> 会取消后续写入，防止失去租约的实例继续与新持有者并发初始化。
    /// </remarks>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var lockHandle = await distributedLock.LockAsync(InitializationLockKey, cancellationToken);
        using var lockScope = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lockHandle.LockLost);

        _ = await InitializeCoreAsync(lockScope.Token);
    }
#if (!LocalIdentity)

    /// <remarks>
    /// 调用方持有 <see cref="InitializationLockKey"/> 并负责提交：写入在调用方的工作单元里，
    /// 锁须一直持有到提交之后，否则另一入口拿到锁时读不到尚未提交的角色，会重复创建。
    /// 同一把锁不可重入，这里不再获取。
    /// </remarks>
    public Task<Role> InitializeWithinLockAsync(CancellationToken cancellationToken = default)
        => InitializeCoreAsync(cancellationToken);
#endif

    private async Task<Role> InitializeCoreAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Initializing system data...");

#if (LocalIdentity)
        var (adminRole, _) = await InitializeRolesAsync(cancellationToken);
        await SeedAdminRolePermissionsAsync(adminRole, cancellationToken);

        var adminUser = await InitializeDefaultAdminAsync(cancellationToken);
        await AssignAdminRoleAsync(adminUser, adminRole, cancellationToken);
#if (IncludeMultiTenancy)
        await InitializeDefaultTenantAsync(adminUser, cancellationToken);
#endif

#if (OpenIddictServer)
        await InitializeOpenIddictAsync(cancellationToken);
#endif

#else
        var (adminRole, _) = await InitializeRolesAsync(cancellationToken);
        await SeedAdminRolePermissionsAsync(adminRole, cancellationToken);
#endif
        logger.LogInformation("System data initialization completed");
        return adminRole;
    }

    private Task<(Role Admin, Role Member)> InitializeRolesAsync(CancellationToken cancellationToken) =>
        roleDomainService.EnsureBuiltInRolesAsync("System administrator with all permissions", cancellationToken);

#if (LocalIdentity)
#if (IncludeMultiTenancy)
    private async Task InitializeDefaultTenantAsync(User adminUser, CancellationToken cancellationToken)
    {
        var options = defaultTenantOptions.Value;
        if (string.IsNullOrWhiteSpace(options.Name) || (await tenantManagement.GetPagedAsync(
                new GetTenantPagedInputDto { Limit = 1 }, cancellationToken)).TotalCount > 0) return;
        var tenant = await tenantManagement.CreateAsync(
#if (TenantWorkspace)
            new CreateTenantInputDto
#else
            new CreateTenantWithAdminInputDto
#endif
        {
            Name = options.Name, DisplayName = options.DisplayName,
#if (!TenantWorkspace)
            AdminEmail = adminOptions.Value.Email,
            AdminPassword = adminOptions.Value.Password ?? throw new InvalidOperationException("DefaultAdmin:Password is required to seed the default tenant administrator.")
#endif
        }, cancellationToken);
#if (TenantWorkspace)
        Guid roleId;
        using (currentTenant.Change(tenant.Id, tenant.Name))
        using (unitOfWorkManager.Begin(requiresNew: true))
            roleId = (await roleDomainService.FindBuiltInAdminAsync(cancellationToken))!.Id;
        await tenantStaff.GrantAsync(tenant.Id, new GrantTenantStaffInputDto
        { HomeUserId = adminUser.Id, RoleIds = [roleId] }, cancellationToken);
#endif
    }
#endif

    private async Task<User> InitializeDefaultAdminAsync(CancellationToken cancellationToken)
    {
        var options = adminOptions.Value;
        var adminUser = await userRepository.GetFirstAsync(u => u.IsSuperAdmin, q => q.OrderBy(u => u.Id), cancellationToken);
        if (adminUser == null)
        {
            adminUser = await userRepository.GetFirstAsync(u => u.Username == options.Username, q => q.OrderBy(u => u.Id), cancellationToken);
            if (adminUser == null)
            {
                // 只有这一步需要口令：缺失时报出键名与提供方式；不合格由领域服务按口令策略报出键名
                if (string.IsNullOrWhiteSpace(options.Password))
                {
                    throw new InvalidOperationException(
                        $"{DefaultAdminOptions.SectionName}:Password is required to create the initial super admin " +
                        $"'{options.Username}'. Provide it through the environment variable " +
                        $"{DefaultAdminOptions.SectionName}__Password or user-secrets.");
                }

                // 实体创建的核心逻辑（口令策略、哈希、超管标记、落库）在领域服务里，
                // 应用层只负责判断"是否需要创建"
                adminUser = await userDomainService.CreateSuperAdminAsync(
                    options.Username,
                    options.Email,
                    options.Password!,
                    options.DisplayName ?? "System Administrator",
                    passwordSubject: $"{DefaultAdminOptions.SectionName}:Password",
                    cancellationToken);
                logger.LogInformation("Default admin user created: {Username}", options.Username);
            }
            else
            {
                userDomainService.PromoteToSuperAdmin(adminUser);
                await userRepository.UpdateAsync(adminUser, cancellationToken);
                logger.LogInformation("Default admin user marked as super admin: {Username}", adminUser.Username);
            }
        }
        else
        {
            logger.LogInformation("Super admin user already exists: {Username}", adminUser.Username);
        }

        return adminUser;
    }

    private async Task AssignAdminRoleAsync(User adminUser, Role adminRole, CancellationToken cancellationToken)
    {
        // 刚建的超管在工作单元内还没落库、按 Id 读不到，它也还没有任何角色，直接用它
        var user = await userRepository.GetWithRolesAsync(adminUser.Id, cancellationToken) ?? adminUser;
        if (!user.IsInRole(adminRole.Id))
        {
            user.AssignRoles([adminRole.Id]);
            await userRepository.UpdateAsync(user, cancellationToken);
            logger.LogInformation("Assigned role {RoleName} to the admin user", AdminConstant.RoleName);
        }
    }

#endif

    /// <summary>在 Admin 角色尚未有过任何授予写入时，把宿主侧可用的全部权限授予它。</summary>
    /// <remarks>
    /// 授权版本为 0 表示从未写入授予，可覆盖角色已创建但播种中断的状态。
    /// 之后的版本新增的权限由 DbMigrator 每次施加迁移后补齐（Admin 只增不减，细分权限用自定义角色）；
    /// 启动过程只做首次播种。
    /// </remarks>
    private async Task SeedAdminRolePermissionsAsync(Role adminRole, CancellationToken cancellationToken)
    {
        var granted = await permissionGrantSeeder.SeedAllAsync(
            PermissionGrantProviderNames.Role,
            adminRole.Id.ToString(),
            currentTenant.IsAvailable ? MultiTenancySides.Tenant : MultiTenancySides.Host,
            cancellationToken);

        if (granted is { } count)
        {
            logger.LogInformation(
                "Seeded permission grants for role {RoleName}: {Count} item(s); DbMigrator tops up permissions added later",
                adminRole.Name,
                count);
        }
    }

#if (OpenIddictServer)
    // 服务 API 登记在 scope 表里，以库为准（开放应用页维护）。启动时只做三件事：
    // 固定定义（标准 scope 与内置 API）对齐到代码值；旧版本按配置镜像出的行补齐目录属性；
    // 配置里库中还没有的项做初始登记。不删任何行：删掉配置项不影响已登记的 API。
    private async Task InitializeOpenIddictAsync(CancellationToken cancellationToken)
    {
        var options = oauthOptions.Value;
        foreach (var scope in OAuthScopes.Fixed(options))
        {
            await EnsureFixedScopeAsync(scope, scope.Name == options.Resource, cancellationToken);
        }

        for (var index = 0; index < options.ApiResources.Length; index++)
        {
            await RegisterApiResourceAsync(options.ApiResources[index], index, cancellationToken);
        }
    }

    private async Task EnsureFixedScopeAsync(OAuthScope scope, bool builtInApi, CancellationToken cancellationToken)
    {
        var existing = await scopeManager.FindByNameAsync(scope.Name, cancellationToken);
        var descriptor = new OpenIddictScopeDescriptor();
        if (existing != null)
        {
            await scopeManager.PopulateAsync(descriptor, existing, cancellationToken);
        }

        var expected = builtInApi
            ? new ServiceApi(scope.Name, scope.Name, scope.DisplayName, scope.Name, ExchangeTarget: true, External: false, Disabled: false, BuiltIn: true)
            : null;
        if (existing != null && descriptor.DisplayName == scope.DisplayName && descriptor.Resources.SetEquals(scope.Resources) &&
            ServiceApiCatalog.Read(descriptor, scope.Name) == expected)
        {
            return;
        }

        descriptor.Name = scope.Name;
        descriptor.DisplayName = scope.DisplayName;
        descriptor.Resources.Clear();
        descriptor.Resources.UnionWith(scope.Resources);
        if (builtInApi)
        {
            ServiceApiCatalog.Write(descriptor, scope.Name, exchangeTarget: true, external: false, disabled: false);
        }

        if (existing == null)
            await scopeManager.CreateAsync(descriptor, cancellationToken);
        else
            await scopeManager.UpdateAsync(existing, descriptor, cancellationToken);
    }

    private async Task RegisterApiResourceAsync(OAuthApiResource api, int index, CancellationToken cancellationToken)
    {
        var existing = await scopeManager.FindByNameAsync(api.ScopeName, cancellationToken);
        if (existing != null)
        {
            var current = new OpenIddictScopeDescriptor();
            await scopeManager.PopulateAsync(current, existing, cancellationToken);
            // 已有目录属性的行不动：界面上的修改以库为准
            if (current.Properties.ContainsKey(ServiceApiCatalog.OwnerClientIdProperty))
                return;

            ServiceApiCatalog.Write(current, api.Owner, exchangeTarget: true, external: false, disabled: false);
            await scopeManager.UpdateAsync(existing, current, cancellationToken);
            logger.LogInformation("Upgraded legacy service API scope {Scope}", api.ScopeName);
            return;
        }

        // 部署配置与库里的数据冲突属于配置错误：报出配置键，启动失败
        await foreach (var other in scopeManager.FindByResourceAsync(api.Name, cancellationToken))
        {
            throw new InvalidOperationException(
                $"OAuth:ApiResources:{index}:Name '{api.Name}' is already the audience of service API " +
                $"'{await scopeManager.GetNameAsync(other, cancellationToken)}'.");
        }

        var descriptor = new OpenIddictScopeDescriptor { Name = api.ScopeName, DisplayName = api.ScopeName };
        descriptor.Resources.Add(api.Name);
        ServiceApiCatalog.Write(descriptor, api.Owner, exchangeTarget: true, external: false, disabled: false);
        await scopeManager.CreateAsync(descriptor, cancellationToken);
        logger.LogInformation("Registered service API {Scope} from OAuth:ApiResources", api.ScopeName);
    }
#endif
}
