#if (RemoteTokenAuth)
using System.Globalization;
using System.Security.Claims;
using CompanyName.ProjectName.Infrastructure.Users;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Security.Claims;
using Leistd.ServiceClient.Http;
using Microsoft.Extensions.Options;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证的无因子豁免：按 Identity 的实时状态判定本人当前是否有可用的第二因子。</summary>
/// <remarks>
/// 口径由 Identity 决定（与登录第二步的方式解析一致，方式暂时不可用不算"无因子"）。
/// 查询失败（Identity 不可达、机器凭据或地址失效、响应异常）记警告并按"有第二因子"处理：不豁免，照常发起二次验证挑战。
/// 不抛出，是因为写入服务连接设置本身也要过二次验证：凭据或地址改错后若查询失败即 5xx，管理员就再也存不进纠正值；
/// 挑战由浏览器登录客户端完成，不依赖机器凭据，本人没有因子时 Identity 会引导先设置。
/// 工作区令牌的 <c>sub</c> 是成员标识，完成认证的是 <c>home_sub</c> 对应的宿主账号，按后者查询；
/// 纯 Bearer 的下游没有工作区功能，也会收到上游交换来的这类令牌，所以不按本服务是否启用工作区裁剪。
/// 机器主体没有用户标识，不豁免，由其余授权要求按原规则拒绝。
/// </remarks>
internal sealed class IdentitySecondFactorStatus(
    IIdentitySecondFactorsApi api,
    IOptions<ClaimTypeOptions> claimTypes,
    ILogger<IdentitySecondFactorStatus> logger) : ISecondFactorStatus
{
    public async Task<bool> HasSecondFactorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        // 与 Identity 签发的工作区声明同名（WorkspaceClaimTypes.HomeUserId）
        var (tenant, userId) = user.FindFirst("home_sub")?.Value is { } homeUserId
            ? ("host", homeUserId)
            : (claimTypes.Value.ReadTenant(user).TenantId?.ToString() ?? "host", claimTypes.Value.FindUserId(user));
        if (!Guid.TryParse(userId, CultureInfo.InvariantCulture, out var id)) return true;
        try
        {
            using var response = await api.GetAsync(tenant, id, cancellationToken);
            var status = await response.ReadContentAsync<SecondFactorStatusResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Identity returned no second-factor status.");
            return status.HasSecondFactor;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception,
                "Second-factor status lookup at Identity failed; requiring step-up instead of exempting the user.");
            return true;
        }
    }

    private sealed record SecondFactorStatusResponse
    {
        public required bool HasSecondFactor { get; init; }
    }
}
#endif
