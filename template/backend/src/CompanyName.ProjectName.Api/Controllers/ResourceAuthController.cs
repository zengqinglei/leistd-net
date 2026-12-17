#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Users.AppServices;
using CompanyName.ProjectName.Application.Users.Dtos;
#if (ResourceBrowserSession)
using CompanyName.ProjectName.Api.Auth.Sessions;
using CompanyName.ProjectName.Application.Shared;
#endif
#if (ResourceBrowserSession)
using System.Globalization;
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
    /// <c>max_age</c> 取被拒请求的 403 里的 <paramref name="maxAge"/>（与 RFC 9470 挑战头同值），缺失或不在 1–3600 秒内时取 5 分钟；
    /// 给小了只会多验证一次，给大了重发时照常被拒，不必另行校验。
    /// </remarks>
    [AllowAnonymous]
    [HttpGet("login")]
    public async Task<IActionResult> LoginAsync(
        [FromServices] IOptions<ClaimTypeOptions> claimTypes,
        string returnUrl = "/workspace",
        bool stepUp = false,
        string? maxAge = null)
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
            // 字符串接收：非法文本不被模型绑定提前拒绝，按缺失处理
            properties.MaxAge = long.TryParse(maxAge, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                                && seconds is >= 1 and <= 3600
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.FromMinutes(5);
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
