#if (ResourceBrowserSession)
using System.Security.Claims;
using Leistd.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace CompanyName.ProjectName.Api.Auth.Sessions;

/// <summary>
/// 二次验证的 OIDC 登录：发起时把当前会话的用户与租户写进受保护的 state，回调时与新主体比对。
/// 认证中心的当前用户可能已不是这个会话的人（别的标签页换了账号），不一致时不签入，原会话不变，
/// 发起页随之收不到完成通知、也就不会以另一个人的身份重发请求。
/// </summary>
internal static class ResourceStepUpChallenge
{
    private const string SubjectItem = "step_up.sub";
    private const string TenantItem = "step_up.tenant";
    private const string PopupItem = "step_up.popup";

    public static void Begin(AuthenticationProperties properties, ClaimsPrincipal session, ClaimTypeOptions claimTypes, bool popup)
    {
        properties.Items[SubjectItem] = claimTypes.FindUserId(session);
        properties.Items[TenantItem] = claimTypes.ReadTenant(session).TenantId?.ToString() ?? string.Empty;
        if (popup) properties.Items[PopupItem] = "true";
    }

    /// <summary>在小窗里完成时向认证中心传 OIDC <c>display=popup</c>；整页兜底用默认页面模式。</summary>
    public static bool IsPopup(AuthenticationProperties? properties) =>
        properties?.Items.ContainsKey(PopupItem) == true;

    public static bool IsStepUp(AuthenticationProperties? properties) =>
        properties?.Items.ContainsKey(SubjectItem) == true;

    public static bool Matches(AuthenticationProperties properties, ClaimsPrincipal principal, ClaimTypeOptions claimTypes) =>
        properties.Items.TryGetValue(SubjectItem, out var subject) &&
        properties.Items.TryGetValue(TenantItem, out var tenant) &&
        string.Equals(subject, claimTypes.FindUserId(principal), StringComparison.Ordinal) &&
        string.Equals(tenant, claimTypes.ReadTenant(principal).TenantId?.ToString() ?? string.Empty, StringComparison.Ordinal);
}
#endif
