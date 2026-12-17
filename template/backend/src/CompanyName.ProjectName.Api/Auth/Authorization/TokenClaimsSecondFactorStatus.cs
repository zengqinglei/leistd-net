#if (RemoteTokenAuth)
using System.Security.Claims;
using CompanyName.ProjectName.Application.Shared;
using Leistd.Security.AspNetCore.StepUp;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证的无因子豁免：读 Identity 签进访问令牌的 <see cref="StepUpStateClaimTypes.HasSecondFactor"/>，不回查。</summary>
/// <remarks>
/// 口径由 Identity 决定（与登录第二步的方式解析一致）；工作区令牌指宿主账号。绑定或去掉因子在本人下一枚令牌生效。
/// 没有声明（机器主体、其他签发方）时不豁免，由其余授权要求按原规则判定。
/// </remarks>
internal sealed class TokenClaimsSecondFactorStatus : ISecondFactorStatus
{
    public Task<bool> HasSecondFactorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
        => Task.FromResult(!bool.TryParse(user.FindFirst(StepUpStateClaimTypes.HasSecondFactor)?.Value, out var has) || has);
}
#endif
