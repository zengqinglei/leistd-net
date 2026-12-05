#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Users.AppServices;
using CompanyName.ProjectName.Application.Users.Dtos;
#if (ResourceBrowserSession)
using CompanyName.ProjectName.Api.Auth.Sessions;
using CompanyName.ProjectName.Application.Shared;
#endif
#if (ResourceBrowserSession && TenantWorkspace)
using CompanyName.ProjectName.Domain.Tenants.Abstractions;
using Leistd.MultiTenancy.Stores;
#endif
#if (ResourceBrowserSession)
using Leistd.MultiTenancy.Context;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
#endif
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
#if (ResourceBrowserSession)
using Microsoft.Extensions.Options;
#endif

namespace CompanyName.ProjectName.Api.Controllers;

[Route("api/v1/auth")]
public sealed class ResourceAuthController(IUserAppService userAppService) : BaseController
{
#if (ResourceBrowserSession)
    /// <summary>发起 OIDC 登录；<paramref name="stepUp"/> 为 true 时是已登录本人的二次验证（前端在新标签页里发起，被拦截时整页跳转）。</summary>
    /// <remarks>
    /// 二次验证要求已有资源会话：原会话的用户与租户写进受保护的 state，回调时比对（见 <see cref="ResourceStepUpChallenge"/>）；
    /// 本次挑战带上 <c>max_age</c> 与多因素 <c>acr_values</c>（后者在重定向事件里写入），认证中心据此只要求第二因子。
    /// <c>max_age</c> 按被拒请求所在租户的策略取：
#if (TenantWorkspace)
    /// 带 <paramref name="workspace"/> 时取该工作区租户的，否则取会话的租户。
    /// 工作区只用于读策略、不随挑战传递：验证只换发本人会话，工作区令牌在重发时按新的本人令牌交换。
#else
    /// 取会话的租户。
#endif
    /// </remarks>
    [AllowAnonymous]
    [HttpGet("login")]
    public async Task<IActionResult> LoginAsync(
        [FromServices] IStepUpPolicyProvider stepUpPolicies,
        [FromServices] IOptions<ClaimTypeOptions> claimTypes,
        [FromServices] ICurrentTenant currentTenant,
#if (TenantWorkspace)
        [FromServices] IIdentityWorkspaceDirectory workspaces,
        [FromServices] ITenantNormalizer tenantNormalizer,
        string? workspace = null,
#endif
        string returnUrl = "/workspace",
        bool stepUp = false,
        CancellationToken cancellationToken = default)
    {
        var properties = new OpenIdConnectChallengeProperties
        {
            RedirectUri = Url.IsLocalUrl(returnUrl) ? returnUrl : "/workspace"
        };
        if (stepUp)
        {
            var session = await HttpContext.AuthenticateAsync(AuthenticationSchemeNames.SessionCookie);
            if (!session.Succeeded) return Unauthorized();
            ResourceStepUpChallenge.Begin(properties, session.Principal, claimTypes.Value);
            Guid? tenantId = claimTypes.Value.ReadTenant(session.Principal).TenantId;
            string? tenantName = null;
#if (TenantWorkspace)
            // 被拒请求的工作区：查不到或已停用时退回会话的租户（只影响 max_age，重发照常按工作区判定）
            if (!string.IsNullOrWhiteSpace(workspace) &&
                await workspaces.FindByNameAsync(tenantNormalizer.NormalizeName(workspace)!, cancellationToken) is { IsActive: true } target)
            {
                (tenantId, tenantName) = (target.Id, target.Name);
            }
#endif
            using (currentTenant.Change(tenantId, tenantName))
            {
                properties.MaxAge = (await stepUpPolicies.GetAsync(cancellationToken)).MaxAge;
            }
        }

        return Challenge(properties, AuthenticationSchemeNames.OpenIdConnect);
    }

#endif
    /// <summary>当前主体：身份资料取自签发方令牌，超管标记与角色取本服务的授权数据。</summary>
    /// <remarks>签发方令牌里的超管与角色声明属于签发方，不授予本服务任何权限。</remarks>
    [Authorize]
    [HttpGet("me")]
    public Task<CurrentResourceUserOutputDto> GetCurrentUserAsync(CancellationToken cancellationToken)
        => userAppService.GetCurrentResourceUserAsync(cancellationToken);
#if (ResourceBrowserSession)

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> LogoutAsync()
    {
        // 本地会话单独退出且不带回跳地址：Cookie 处理器见到回跳地址就写 302，会盖过随后输出的退出表单（表单不改状态码）
        await HttpContext.SignOutAsync(AuthenticationSchemeNames.SessionCookie);
        // 本地先退出，Identity 不可达或用户中途离开时也已生效；SSO 结束之前，本浏览器的下一次登录要求重新认证
        ResourceSignOutMarker.Set(HttpContext);
        return SignOut(AuthenticationSchemeNames.OpenIdConnect);
    }
#endif
}
#endif
