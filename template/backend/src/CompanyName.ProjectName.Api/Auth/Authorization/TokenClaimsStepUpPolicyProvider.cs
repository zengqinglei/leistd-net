#if (RemoteTokenAuth)
using System.Globalization;
using CompanyName.ProjectName.Application.Shared;
using Leistd.Security.AspNetCore.StepUp;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证的开关与有效期取自 Identity 签进当前访问令牌的声明（<see cref="StepUpStateClaimTypes"/>），本服务不另设、不回查。</summary>
/// <remarks>
/// 工作区请求的主体是工作区令牌，自然取工作区租户的策略。Identity 改了策略，在本人下一枚令牌生效。
/// 令牌没有声明或有效期不在 1–60 分钟内时取严：开启、5 分钟。
/// </remarks>
internal sealed class TokenClaimsStepUpPolicyProvider(IHttpContextAccessor httpContextAccessor) : IStepUpPolicyProvider
{
    private const long MinMaxAgeSeconds = 60;
    private const long MaxMaxAgeSeconds = 3600;
    private static readonly TimeSpan DefaultMaxAge = TimeSpan.FromMinutes(5);

    public Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default)
    {
        var user = httpContextAccessor.HttpContext?.User;
        var enabled = !bool.TryParse(user?.FindFirst(StepUpStateClaimTypes.Enabled)?.Value, out var on) || on;
        var maxAge = long.TryParse(user?.FindFirst(StepUpStateClaimTypes.MaxAge)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                     && seconds is >= MinMaxAgeSeconds and <= MaxMaxAgeSeconds
            ? TimeSpan.FromSeconds(seconds)
            : DefaultMaxAge;
        return Task.FromResult(new StepUpPolicy(enabled, maxAge));
    }
}
#endif
