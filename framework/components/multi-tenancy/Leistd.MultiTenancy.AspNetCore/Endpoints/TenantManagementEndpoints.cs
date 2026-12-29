using Leistd.Data.Paging;
using Leistd.MultiTenancy.Context;
using Leistd.MultiTenancy.Management;
using Leistd.MultiTenancy.AspNetCore.Middlewares;
using Leistd.MultiTenancy.Resolution;
using Leistd.MultiTenancy.Stores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Leistd.MultiTenancy.Management.Dtos;

namespace Leistd.MultiTenancy.AspNetCore.Endpoints;

/// <summary>租户管理与租户连接的 HTTP 端点。</summary>
public static class TenantManagementEndpoints
{
    /// <summary>端点名前缀，宿主按名字给个别端点追加约定时使用。</summary>
    public const string NamePrefix = "Leistd.MultiTenancy.";

    /// <summary>
    /// 映射租户管理：<c>GET /</c>、<c>GET /{id}</c>、<c>POST /</c>、<c>PUT /{id}</c>、<c>PUT /{id}/activation</c>、
    /// <c>DELETE /{id}</c>；全部需要授权，匿名的租户发现端点由 <see cref="MapTenantDiscovery"/> 另行映射。
    /// </summary>
    /// <remarks>
    /// 创建请求体按 <typeparamref name="TCreateInput"/> 绑定：宿主派生 <see cref="CreateTenantInputDto"/>
    /// 携带开通需要的更多信息，开通器从上下文里取回。
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapGroup("/api/v1/tenants").MapTenantManagement&lt;CreateTenantWithAdminInputDto&gt;(options =&gt;
    /// {
    ///     options.ReadPolicy = "App.Tenants";
    ///     options.CreatePolicy = "App.Tenants.Create";
    ///     options.UpdatePolicy = "App.Tenants.Update";
    ///     options.DeletePolicy = "App.Tenants.Delete";
    /// });
    /// </code>
    /// </example>
    /// <typeparam name="TCreateInput">创建请求体类型。</typeparam>
    /// <param name="endpoints">路由构建器（通常是宿主的路由组）。</param>
    /// <param name="configure">授权口径。</param>
    /// <returns>承载这组端点的路由组。</returns>
    public static RouteGroupBuilder MapTenantManagement<TCreateInput>(
        this IEndpointRouteBuilder endpoints,
        Action<TenantManagementEndpointOptions> configure)
        where TCreateInput : CreateTenantInputDto
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new TenantManagementEndpointOptions();
        configure(options);
        options.Validate();

        // 不在组上套无参 RequireAuthorization：每个端点都已声明具名策略，再叠一层宿主默认策略
        // 等于替宿主给管理端点追加了它没要求过的主体条件（机器主体因此会被静默拒绝）。
        var group = endpoints.MapGroup(string.Empty);

        group.MapGet(string.Empty, (
                ITenantManagementService service,
                CancellationToken cancellationToken,
                int offset = 0,
                int limit = PageRequest.DefaultLimit,
                string? keyword = null,
                bool? isActive = null)
                => service.GetPagedAsync(
                    new GetTenantPagedInputDto { Offset = offset, Limit = limit, Keyword = keyword, IsActive = isActive },
                    cancellationToken))
            .WithName(NamePrefix + "GetTenants")
            .RequireAuthorization(options.ReadPolicy);

        group.MapGet("{id:guid}", (Guid id, ITenantManagementService service, CancellationToken cancellationToken)
                => service.GetAsync(id, cancellationToken))
            .WithName(NamePrefix + "GetTenant")
            .RequireAuthorization(options.ReadPolicy);

        group.MapPost(string.Empty, (TCreateInput input, ITenantManagementService service, CancellationToken cancellationToken)
                => service.CreateAsync(input, cancellationToken))
            .WithName(NamePrefix + "CreateTenant")
            .RequireAuthorization(options.CreatePolicy);

        group.MapPut("{id:guid}", (Guid id, UpdateTenantInputDto input, ITenantManagementService service, CancellationToken cancellationToken)
                => service.UpdateAsync(id, input, cancellationToken))
            .WithName(NamePrefix + "UpdateTenant")
            .RequireAuthorization(options.UpdatePolicy);

        group.MapPut("{id:guid}/activation", (
                Guid id,
                UpdateTenantActivationInputDto input,
                ITenantManagementService service,
                CancellationToken cancellationToken)
                => service.SetActivationAsync(id, input, cancellationToken))
            .WithName(NamePrefix + "SetTenantActivation")
            .RequireAuthorization(options.UpdatePolicy);

        group.MapDelete("{id:guid}", async (Guid id, ITenantManagementService service, CancellationToken cancellationToken) =>
            {
                await service.DeleteAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName(NamePrefix + "DeleteTenant")
            .RequireAuthorization(options.DeletePolicy);

        return group;
    }

    /// <summary>用 <see cref="CreateTenantInputDto"/> 作为创建请求体映射租户管理，见 <see cref="MapTenantManagement{TCreateInput}"/>。</summary>
    /// <param name="endpoints">路由构建器（通常是宿主的路由组）。</param>
    /// <param name="configure">授权口径。</param>
    /// <returns>承载这组端点的路由组。</returns>
    public static RouteGroupBuilder MapTenantManagement(
        this IEndpointRouteBuilder endpoints,
        Action<TenantManagementEndpointOptions> configure)
        => endpoints.MapTenantManagement<CreateTenantInputDto>(configure);

    /// <summary>映射匿名的租户发现端点：<c>GET /by-host</c> 与 <c>POST /by-email-domain</c>。</summary>
    /// <remarks>
    /// <para>与管理端点分开映射，宿主可以把它们挂在匿名接口的统一前缀下。</para>
    /// <para><c>by-host</c> 复用中间件对本请求的解析结论，回答“这个请求会落在哪个租户”，只回租户名。
    /// <c>by-email-domain</c> 按请求体里的邮箱域名段返回登记了它的启用租户（名称与显示名，按名称排序）；域名不合法或未登记一律返回空列表，
    /// 不查用户表，可用 <see cref="TenantDiscoveryEndpointOptions.MapEmailDomainDiscovery"/> 关闭。
    /// 不提供按租户名或账号查租户的匿名端点，避免暴露启用状态与账号归属。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapGroup("/api/v1/tenants").MapTenantDiscovery();
    /// </code>
    /// </example>
    /// <param name="endpoints">路由构建器（通常是宿主的租户资源路由组）。</param>
    /// <param name="configure">可选配置。</param>
    /// <returns>承载这组端点的路由组。</returns>
    public static RouteGroupBuilder MapTenantDiscovery(
        this IEndpointRouteBuilder endpoints,
        Action<TenantDiscoveryEndpointOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var options = new TenantDiscoveryEndpointOptions();
        configure?.Invoke(options);

        var group = endpoints.MapGroup(string.Empty);

        group.MapGet("by-host", async (HttpContext httpContext, ITenantResolver resolver, ICurrentTenant currentTenant) =>
            {
                // 取中间件本请求的结论而不是另起域名贡献者：宿主定制解析方式时，探测与真实请求必须给出同一个答案。
                // 未挂中间件时才自己跑一次链。
                var resolved = httpContext.Items[MultiTenancyMiddleware.ResolveResultKey] as TenantResolveResult
                               ?? await resolver.ResolveAsync();

                if (resolved.TenantIdOrName is { Length: > 0 } tenantIdOrName)
                {
                    // 中间件已按同一条链校验过该租户（不存在或已停用已被拒）。匿名响应只回名字，不含标识与启用状态。
                    return new TenantByHostOutputDto
                    {
                        Decision = HostTenantDecision.Tenant,
                        Tenant = new AnonymousTenantOutputDto { Name = currentTenant.Name ?? tenantIdOrName }
                    };
                }

                // 有贡献者定案却没有租户，是"受管域内但不指向租户"，必须与"没有谁表态"分开回传
                return new TenantByHostOutputDto
                {
                    Decision = resolved.AppliedResolver is null ? HostTenantDecision.Undecided : HostTenantDecision.Host
                };
            })
            .WithName(NamePrefix + "FindTenantByHost")
            .AllowAnonymous();

        if (options.MapEmailDomainDiscovery)
        {
            // POST：域名是用户输入，不进 URL 与访问日志
            group.MapPost("by-email-domain", async (
                    TenantsByEmailDomainInputDto input,
                    IServiceProvider services,
                    CancellationToken cancellationToken) =>
                {
                    var store = services.GetService<ITenantDomainStore>();
                    var tenants = store is not null && TenantDomainNames.Normalize(input.Domain) is { } domain
                        ? await store.FindTenantsByLoginEmailDomainAsync(domain, cancellationToken)
                        : [];

                    return new TenantsByEmailDomainOutputDto
                    {
                        Tenants = [.. tenants.Select(tenant => new DiscoveredTenantOutputDto { Name = tenant.Name, DisplayName = tenant.DisplayName })]
                    };
                })
                .WithName(NamePrefix + "FindTenantsByEmailDomain")
                .AllowAnonymous();
        }

        return group;
    }

    /// <summary>
    /// 映射租户连接的管理端点：<c>GET /{tenantId}</c>、<c>PUT /{tenantId}/{name}</c>、<c>DELETE /{tenantId}/{name}?expectedVersion=</c>。
    /// </summary>
    /// <remarks>
    /// <para>管理面只回名字与版本；下发连接串的机器读端点由 <see cref="MapTenantConnectionMachineReads"/> 另行映射，
    /// 宿主可以把它挂在内部路由前缀下，边缘按前缀统一拦截。</para>
    /// <para>每个端点只挂自己的命名策略，路由组上不叠宿主的默认策略（默认策略通常要求自然人，会拒绝机器令牌）。
    /// 连接名不合法返回带码的 400；启用中的租户改变数据落点返回 409。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapGroup("/api/v1/tenant-connections").MapTenantConnections(options =&gt; options.ManagePolicy = "App.Tenants.Update");
    /// </code>
    /// </example>
    /// <param name="endpoints">路由构建器（通常是宿主的路由组）。</param>
    /// <param name="configure">授权口径。</param>
    /// <returns>承载这组端点的路由组。</returns>
    public static RouteGroupBuilder MapTenantConnections(
        this IEndpointRouteBuilder endpoints,
        Action<TenantConnectionEndpointOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new TenantConnectionEndpointOptions();
        configure(options);
        options.Validate();

        // 路由组上不挂默认策略：它通常要求自然人，会让机器令牌 403。组件不替宿主指定认证方案：
        // 具名策略省略方案时，由认证结果决定 Challenge 还是 Forbid，再由宿主默认方案回应；策略指定方案时用该方案。
        var group = endpoints.MapGroup(string.Empty);

        group.MapGet("{tenantId:guid}", (Guid tenantId, ITenantConnectionManagementService service, CancellationToken cancellationToken)
                => service.GetListAsync(tenantId, cancellationToken))
            .WithName(NamePrefix + "GetTenantConnections")
            .RequireAuthorization(options.ManagePolicy);

        group.MapPut("{tenantId:guid}/{name}", (
                Guid tenantId,
                string name,
                UpsertTenantConnectionInputDto input,
                ITenantConnectionManagementService service,
                CancellationToken cancellationToken)
                => service.SetAsync(tenantId, name, input, cancellationToken))
            .WithName(NamePrefix + "SetTenantConnection")
            .RequireAuthorization(options.ManagePolicy);

        group.MapDelete("{tenantId:guid}/{name}", async (
                Guid tenantId,
                string name,
                long expectedVersion,
                ITenantConnectionManagementService service,
                CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(tenantId, name, expectedVersion, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName(NamePrefix + "RemoveTenantConnection")
            .RequireAuthorization(options.ManagePolicy);

        return group;
    }

    /// <summary>映射租户连接的机器读端点：运行时连接、连接名、库目录与迁移目标。</summary>
    /// <remarks>
    /// <para><c>/runtime</c> 与 <c>/migration</c> 下发明文连接串，一次只回被问到的那个连接名；
    /// <c>/databases</c> 只回指纹与租户归属，<c>/names</c> 只回以必填前缀开头的连接名，都不下发连接串，因此与 <c>/runtime</c> 同属读路由权限。
    /// 远端连接存储（<c>Leistd.MultiTenancy.ServiceClient</c>）按这四条路由回源，默认前缀见
    /// <c>RemoteTenantConnectionClientOptions.DefaultRoutePrefix</c>。</para>
    /// <para>策略为空的端点不映射：不签发机器令牌的部署不必调用本方法。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// app.MapGroup("/internal/v1/tenant-connections").MapTenantConnectionMachineReads(options =&gt;
    /// {
    ///     options.RuntimeReadPolicy = "TenantConnection.RuntimeRead";
    ///     options.MigrationReadPolicy = "TenantConnection.MigrationRead";
    /// });
    /// </code>
    /// </example>
    /// <param name="endpoints">路由构建器（通常是宿主的内部路由组）。</param>
    /// <param name="configure">授权口径。</param>
    /// <returns>承载这组端点的路由组。</returns>
    public static RouteGroupBuilder MapTenantConnectionMachineReads(
        this IEndpointRouteBuilder endpoints,
        Action<TenantConnectionMachineReadEndpointOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new TenantConnectionMachineReadEndpointOptions();
        configure(options);

        var group = endpoints.MapGroup(string.Empty);

        if (!string.IsNullOrWhiteSpace(options.RuntimeReadPolicy))
        {
            group.MapGet("runtime/{tenantId:guid}", (
                    Guid tenantId,
                    string? name,
                    ITenantConnectionManagementService service,
                    CancellationToken cancellationToken)
                    => service.GetRuntimeAsync(tenantId, name ?? string.Empty, cancellationToken))
                .WithName(NamePrefix + "GetRuntimeTenantConnection")
                .RequireAuthorization(options.RuntimeReadPolicy);

            group.MapGet("names/{tenantId:guid}", (
                    Guid tenantId,
                    string? prefix,
                    ITenantConnectionManagementService service,
                    CancellationToken cancellationToken)
                    => service.GetNameListAsync(tenantId, prefix ?? string.Empty, cancellationToken))
                .WithName(NamePrefix + "GetTenantConnectionNames")
                .RequireAuthorization(options.RuntimeReadPolicy);
        }

        if (!string.IsNullOrWhiteSpace(options.RuntimeReadPolicy))
        {
            // 不含连接串，因此与运行时路由同一档权限，常驻服务不必申请 DDL 身份。
            // activeOnly 必填、缺失即 400：它决定停用租户的库是否参与，不替调用方选数据范围。
            group.MapGet("databases", (
                    string? name,
                    bool activeOnly,
                    ITenantConnectionManagementService service,
                    CancellationToken cancellationToken)
                    => service.GetDatabaseListAsync(name ?? string.Empty, activeOnly, cancellationToken))
                .WithName(NamePrefix + "GetTenantDatabases")
                .RequireAuthorization(options.RuntimeReadPolicy);
        }

        if (!string.IsNullOrWhiteSpace(options.MigrationReadPolicy))
        {
            group.MapGet("migration", (string? name, ITenantConnectionManagementService service, CancellationToken cancellationToken)
                    => service.GetMigrationListAsync(name ?? string.Empty, cancellationToken))
                .WithName(NamePrefix + "GetMigrationTenantConnections")
                .RequireAuthorization(options.MigrationReadPolicy);
        }

        return group;
    }
}
