#if (RemoteTokenAuth)
using System.Globalization;
using System.Security.Claims;
#if (TenantWorkspace)
using CompanyName.ProjectName.Application.Shared;
#endif
using CompanyName.ProjectName.Infrastructure.Users;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Security.Claims;
using Leistd.ServiceClient.Http;
using Microsoft.Extensions.Options;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证的无因子豁免：按 Identity 的实时状态判定本人当前是否有可用的第二因子。</summary>
/// <remarks>
/// 口径由 Identity 决定（与登录第二步的方式解析一致，方式暂时不可用不算"无因子"）。
/// 查询失败照常抛出，不当作豁免。
#if (TenantWorkspace)
/// 工作区主体的 <c>sub</c> 是成员标识，完成认证的是 <c>home_sub</c> 对应的宿主账号，按后者查询。
#endif
/// </remarks>
internal sealed class IdentitySecondFactorStatus(IIdentitySecondFactorsApi api, IOptions<ClaimTypeOptions> claimTypes)
    : ISecondFactorStatus
{
    public async Task<bool> HasSecondFactorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
#if (TenantWorkspace)
        var (tenant, userId) = user.FindFirst(WorkspaceClaimTypes.HomeUserId)?.Value is { } homeUserId
            ? ("host", homeUserId)
            : (claimTypes.Value.ReadTenant(user).TenantId?.ToString() ?? "host", claimTypes.Value.FindUserId(user));
#else
        var tenant = claimTypes.Value.ReadTenant(user).TenantId?.ToString() ?? "host";
        var userId = claimTypes.Value.FindUserId(user);
#endif
        using var response = await api.GetAsync(tenant, Guid.Parse(userId!, CultureInfo.InvariantCulture), cancellationToken);
        var status = await response.ReadContentAsync<SecondFactorStatusResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Identity returned no second-factor status.");
        return status.HasSecondFactor;
    }

    private sealed record SecondFactorStatusResponse
    {
        public required bool HasSecondFactor { get; init; }
    }
}
#endif
