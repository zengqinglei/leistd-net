#if (OpenIddictServer || RemoteTokenAuth)
using CompanyName.ProjectName.Api.Auth.Authorization;
using Leistd.Security.Claims;
#endif
using CompanyName.ProjectName.Api.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>路由约定：业务端点以 <c>/api/v1/</c> 开头（api.md §6），机器端点与 <c>/internal/v1/</c> 一一对应（服务调用规范）。</summary>
/// <remarks>
/// 判定在宿主实际映射出的端点上做，控制器与组件的 Minimal API 端点一起覆盖；
/// 协议与基础设施端点的路径由外部约定决定，列入带理由的白名单。
/// </remarks>
public sealed class RouteConventionTests(ProjectWebApplicationFactory factory)
    : IClassFixture<ProjectWebApplicationFactory>
{
    /// <summary>不受版本前缀约束的路由，每项写明理由；以 <c>/</c> 结尾的按前缀匹配，其余按整条路由匹配。</summary>
    private static readonly RouteExemption[] Exemptions =
    [
        new("/connect/", "OIDC 协议端点，路径由客户端配置与发现文档约定"),
        new("/hubs/", "实时连接端点，不是版本化的资源接口"),
        new("/healthz/", "部署探针，路径由编排配置引用"),
        new("/{*path:nonfile}", "SPA 回落：未命中接口与静态文件的路径交给前端路由"),
        .. ServerPaths.All.SelectMany(prefix => new RouteExemption[]
        {
            new(prefix, "SPA 回落前的服务端路径兜底：未知路径答 404，不落到前端页面"),
            new(prefix + "/{**path}", "同上，覆盖该前缀下的任意未知路径"),
        }),
    ];

    /// <summary>允许匿名写入（非 GET）的前缀，每项写明理由；匿名写端点是未登录者可触发的副作用，范围必须是有意划定的。</summary>
    private static readonly RouteExemption[] AnonymousWritePrefixes =
    [
        new("/api/v1/public/", "公开接口：面向未登录访客"),
        new("/api/v1/webhooks/", "第三方回调：由提供方签名验证，不是登录会话"),
        new("/api/v1/auth/", "登录、注册、找回口令等认证前动作"),
        new("/connect/", "OIDC 协议端点"),
        new("/api/v1/tenants/by-email-domain", "框架租户发现：只读查询，用 POST 让用户输入不进 URL 与访问日志"),
    ];

    /// <summary>宿主映射的端点全部满足约定。</summary>
    [Fact]
    public void Mapped_endpoints_are_versioned_or_exempted()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        // 防止取错数据源后变成"零个端点、零个问题"的空转通过
        Assert.Contains(endpoints.OfType<RouteEndpoint>(), endpoint => endpoint.RoutePattern.RawText == "/healthz/live");
        Assert.Empty(FindViolations(endpoints, Exemptions));
    }

    /// <summary>匿名的非 GET 端点只出现在白名单前缀下。</summary>
    [Fact]
    public void Anonymous_write_endpoints_are_confined_to_the_allowed_prefixes()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        Assert.Empty(FindAnonymousWriteViolations(endpoints));
    }

    /// <summary>逐端点判定：白名单外的匿名写端点被报出，匿名读与需要登录的写端点不报。</summary>
    [Fact]
    public void Anonymous_write_endpoints_outside_the_allowed_prefixes_are_reported_per_endpoint()
    {
        Endpoint[] endpoints =
        [
            Route("/api/v1/auth/session-login", "POST", anonymous: true),
            Route("/api/v1/orders", "POST", anonymous: true),
            Route("/api/v1/orders", "GET", anonymous: true),
            Route("/api/v1/orders/{id}", "DELETE", anonymous: false),
        ];

        var violations = FindAnonymousWriteViolations(endpoints);

        Assert.Equal(["POST /api/v1/orders"], violations.Select(v => v.Split(':')[0]));
    }

    /// <summary>合规、违规与白名单的端点各一：只有不带版本前缀且不在白名单的被报出。</summary>
    [Fact]
    public void Unversioned_routes_outside_the_exemptions_are_reported()
    {
        Endpoint[] endpoints =
        [
            Route("api/v1/orders/{id}"),
            Route("/api/orders"),
            Route("/hubs/orders"),
            Route("/api"),
        ];

        // 整条匹配的豁免只放过它自己："/api" 不能顺带放过 "/api/orders"
        var violation = Assert.Single(FindViolations(endpoints, [new("/hubs/", "夹具：实时连接"), new("/api", "夹具：接口兜底")]));

        Assert.Contains("/api/orders", violation);
    }

#if (OpenIddictServer || RemoteTokenAuth)
    /// <summary>机器端点与内部前缀一一对应：机器端点都在 <c>/internal/v1/</c> 下，内部前缀下也只有机器端点。</summary>
    [Fact]
    public async Task Machine_endpoints_and_the_internal_prefix_match_one_to_one()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;
        var policies = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
#if (OpenIddictServer)

        // 防空转：Identity 至少映射了二次验证状态这个机器端点
        Assert.NotEmpty(await ClassifyAsync(endpoints, policies.GetPolicyAsync).Where(entry => entry.Machine).ToListAsync());
#endif
        Assert.Empty(await FindMachineViolationsAsync(endpoints, policies.GetPolicyAsync));
    }

    /// <summary>逐端点判定：同一路径上一个方法是机器端点、另一个不是时，不是的那个被报出；任何登记了机器 scope 要求的策略都算机器策略。</summary>
    [Fact]
    public async Task Machine_and_internal_mismatches_are_reported_per_endpoint()
    {
        var machine = new AuthorizationPolicyBuilder().AddRequirements(new MachineScopeRequirement("orders-api", new ClaimTypeOptions())).Build();
        var human = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        Endpoint[] endpoints =
        [
            Route("/internal/v1/orders", "GET", "Orders.Machine"),
            Route("/internal/v1/orders", "POST", "Orders.Human"),
            Route("/api/v1/orders/runtime", "GET", "Orders.Machine"),
            Route("/api/v1/orders", "GET", "Orders.Human"),
        ];

        var violations = await FindMachineViolationsAsync(endpoints,
            name => Task.FromResult<AuthorizationPolicy?>(name == "Orders.Machine" ? machine : human));

        Assert.Equal(["POST /internal/v1/orders", "GET /api/v1/orders/runtime"], violations.Select(v => v.Split(':')[0]));
    }

    private static async Task<List<string>> FindMachineViolationsAsync(
        IEnumerable<Endpoint> endpoints, Func<string, Task<AuthorizationPolicy?>> getPolicy) =>
        await ClassifyAsync(endpoints, getPolicy)
            .Where(entry => entry.Machine != entry.Path.StartsWith("/internal/v1/", StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Machine
                ? $"{entry.Method} {entry.Path}: machine endpoint outside /internal/v1/"
                : $"{entry.Method} {entry.Path}: non-machine endpoint under /internal/v1/")
            .ToListAsync();

    private static async IAsyncEnumerable<(string Method, string Path, bool Machine)> ClassifyAsync(
        IEnumerable<Endpoint> endpoints, Func<string, Task<AuthorizationPolicy?>> getPolicy)
    {
        foreach (var endpoint in endpoints.OfType<RouteEndpoint>())
        {
            var machine = false;
            foreach (var data in endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Where(data => data.Policy is not null))
            {
                machine |= (await getPolicy(data.Policy!))?.Requirements.OfType<MachineScopeRequirement>().Any() == true;
            }

            var path = "/" + endpoint.RoutePattern.RawText?.TrimStart('/');
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];
            foreach (var method in methods)
            {
                yield return (method, path, machine);
            }
        }
    }

    private static RouteEndpoint Route(string pattern, string method, string policy) =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), order: 0,
            new EndpointMetadataCollection(new AuthorizeAttribute(policy), new HttpMethodMetadata([method])), pattern);

#endif
    private static List<string> FindViolations(IEnumerable<Endpoint> endpoints, IReadOnlyList<RouteExemption> exemptions) =>
        endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.TrimStart('/'))
            .Where(path => !path.StartsWith("/api/v1/", StringComparison.Ordinal) &&
                           !path.StartsWith("/internal/v1/", StringComparison.Ordinal))
            .Where(path => !exemptions.Any(exemption => exemption.Covers(path)))
            .Distinct()
            .Select(path => $"{path}: route is not under /api/v1/ or /internal/v1/ and has no exemption")
            .ToList();

    private static List<string> FindAnonymousWriteViolations(IEnumerable<Endpoint> endpoints)
    {
        var violations = new List<string>();
        foreach (var endpoint in endpoints.OfType<RouteEndpoint>().Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null))
        {
            var path = "/" + endpoint.RoutePattern.RawText?.TrimStart('/');
            // 没有声明方法的端点（健康检查、回退）不是写接口
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            foreach (var method in methods.Where(m => !HttpMethods.IsGet(m)))
            {
                if (!AnonymousWritePrefixes.Any(prefix => prefix.Covers(path)))
                {
                    violations.Add($"{method} {path}: anonymous write endpoint outside the allowed prefixes");
                }
            }
        }

        return violations;
    }

    private static RouteEndpoint Route(string pattern, string method, bool anonymous) =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), order: 0,
            new EndpointMetadataCollection(anonymous ? new AllowAnonymousAttribute() : new AuthorizeAttribute(), new HttpMethodMetadata([method])), pattern);

    private static RouteEndpoint Route(string pattern) =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), order: 0, EndpointMetadataCollection.Empty, pattern);

    private sealed record RouteExemption(string Route, string Reason)
    {
        public bool Covers(string path) => Route.EndsWith('/')
            ? path.StartsWith(Route, StringComparison.Ordinal)
            : path == Route;
    }
}
