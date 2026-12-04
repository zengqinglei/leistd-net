using System.Globalization;
using Leistd.Security.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Leistd.Security.AspNetCore.StepUp;

// acr 与 auth_time 是 OIDC 标准声明名；资源服务按访问令牌的声明原样构建主体，不做映射。
// 不满足时不调用 Fail：显式失败会让评估结果只剩失败原因、丢掉其余未满足的要求，宿主就分不清
// "只差二次验证"与"同时也没有权限"。挑战参数随请求交给宿主的结果处理器。
internal sealed class StepUpAuthorizationHandler(
    IStepUpPolicyProvider policies,
    ISecondFactorStatus secondFactors,
    IOptionsMonitor<StepUpOptions> options,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider timeProvider) : AuthorizationHandler<StepUpRequirement>
{
    internal static readonly object ChallengeKey = new();

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, StepUpRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        var policy = await policies.GetAsync();
        // 开关只管「敏感管理操作要求近期验证」；要求第二因子的端点（资金类）不随它关闭
        if (!policy.Enabled && !requirement.RequireFactor)
        {
            context.Succeed(requirement);
            return;
        }

        var acr = options.CurrentValue.Acr;
        var maxAge = policy.MaxAge;
        if (context.User.FindFirst("acr")?.Value == acr &&
            long.TryParse(context.User.FindFirst("auth_time")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var authTime) &&
            timeProvider.GetUtcNow().ToUnixTimeSeconds() - authTime <= (long)maxAge.TotalSeconds)
        {
            context.Succeed(requirement);
            return;
        }

        if (!requirement.RequireFactor && !await secondFactors.HasSecondFactorAsync(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        if ((context.Resource as HttpContext ?? httpContextAccessor.HttpContext) is { } httpContext)
            httpContext.Items[ChallengeKey] = new StepUpChallenge(SecurityErrorCodes.StepUpRequired, acr, maxAge);
    }
}
