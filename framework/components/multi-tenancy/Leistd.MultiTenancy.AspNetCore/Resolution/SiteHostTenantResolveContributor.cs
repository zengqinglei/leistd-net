using Microsoft.AspNetCore.Http;
using Leistd.MultiTenancy.Resolution;
using Leistd.MultiTenancy.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace Leistd.MultiTenancy.AspNetCore.Resolution;

/// <summary>按租户登记的站点域名解析租户：请求主机名等于某个租户的站点域名时定案为该租户。</summary>
/// <remarks>
/// 排在 Claim 贡献者之后、子域名贡献者之前：精确登记优先于 <c>DomainFormat</c> 格式匹配，匿名请求的结论不被请求头改写。
/// 未注册 <see cref="ITenantDomainStore"/> 或未命中时不表态，交给后续贡献者。
/// </remarks>
public class SiteHostTenantResolveContributor : ITenantResolveContributor
{
    /// <inheritdoc />
    public string Name => "SiteHost";

    /// <inheritdoc />
    public async Task ResolveAsync(TenantResolveContext context)
    {
        var store = context.ServiceProvider.GetService<ITenantDomainStore>();
        var httpContext = context.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext;
        if (store is null || httpContext is null)
        {
            return;
        }

        // localhost、IP 等不可能登记的主机名在这里就返回，不查库
        if (TenantDomainNames.Normalize(httpContext.Request.Host.Host) is not { } host)
        {
            return;
        }

        if (await store.FindTenantIdBySiteHostAsync(host, httpContext.RequestAborted) is { } tenantId)
        {
            context.TenantIdOrName = tenantId.ToString();
        }
    }
}
