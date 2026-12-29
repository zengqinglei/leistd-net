#if (RemoteTokenAuth)
using Leistd.ExceptionHandling;
using Leistd.Security.AspNetCore.StepUp;
#endif
using Leistd.OperationRecords.AspNetCore.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>授权结果里本应用专有的处置：<b>被拒的写操作补一条失败的操作记录</b>。其余一切按默认处理。</summary>
/// <remarks>
/// <para><b>ASP.NET Core 只认一个 <see cref="IAuthorizationMiddlewareResultHandler"/>。</b>框架侧刻意不接管这个扩展点
/// （占住它，宿主唯一的授权处置入口就没了），只提供
/// <c>HttpContext.RecordDeniedOperationAsync()</c> 这个零件，由这里一行调用。</para>
/// <para><b>补记是无条件的。</b><c>[Authorize(Policy = ...)]</c> 的拒绝发生在授权阶段，
/// 请求到不了应用服务，那里的记录调用看不见它——于是"谁在反复尝试他没有的权限"这类问题
/// 没有任何痕迹可查。资源服务形态没有本地账号，但一样有带策略的写端点，
/// 把补记放进本地身份的守卫里会让那半边静默没有审计。</para>
#if (RemoteTokenAuth)
/// <para><b>本地成员被拒带错误码。</b>授权拒绝通常只有 403 状态码；唯独 <see cref="LocalMemberAccessRequirement"/>
/// 的拒绝（本服务停用了该成员、或没有成员行）要让界面区分"没有这项权限"与"整个人在本服务不可用"，
/// 因此转成带 <c>User:*</c> 错误码的业务异常，由全局异常处理按映射写出 403 ProblemDetails。认证失败仍是 401，不经这里。</para>
/// <para><b>只差二次验证时按调用方式回应。</b>未满足的要求全部是 step-up 时（缺权限、成员被拒都不算），
/// 带 <c>Authorization</c> 头的调用方收到 RFC 9470 的 401 挑战，浏览器会话收到 <c>Security:StepUpRequired</c> 的 403，
/// 前端据此弹窗完成验证后重发；403 带 <c>maxAge</c>，前端交给登录入口作 OIDC <c>max_age</c>。这不是越权，不补记失败的操作记录。</para>
#endif
/// </remarks>
public sealed class ApiAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler defaultHandler = new();
#if (RemoteTokenAuth)

    private static readonly object StepUpMaxAgeItem = new();

    /// <summary>二次验证的 403 问题详情带上本次判定的有效期 <c>maxAge</c>（整秒），在 <c>CustomizeProblemDetails</c> 里调用。</summary>
    public static void AddStepUpMaxAge(ProblemDetailsContext context)
    {
        if (context.HttpContext.Items.TryGetValue(StepUpMaxAgeItem, out var maxAge))
            context.ProblemDetails.Extensions["maxAge"] = maxAge;
    }
#endif

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
#if (RemoteTokenAuth)
            // 只差二次验证不是越权：前端验证后会重发同一请求，不记失败的操作记录
            if (context.FindStepUpChallenge(authorizeResult) is { } challenge)
            {
                if (context.Request.Headers.ContainsKey("Authorization"))
                {
                    await context.ChallengeStepUpAsync(challenge);
                    return;
                }

                // 与 Bearer 挑战头的 max_age 同值：前端发起验证时原样带给登录入口
                context.Items[StepUpMaxAgeItem] = (long)challenge.MaxAge.TotalSeconds;
                throw new BusinessException(challenge.ErrorCode, "Recent multi-factor authentication is required.");
            }

#endif
            // 记不记由端点上的 [OperationRecordAction] 决定；没打注解就什么都不做。
            await context.RecordDeniedOperationAsync();
#if (RemoteTokenAuth)

            if (authorizeResult.AuthorizationFailure?.FailureReasons
                    .OfType<LocalMemberAccessFailureReason>().FirstOrDefault() is { } reason)
            {
                throw new BusinessException(reason.ErrorCode, reason.Message);
            }
#endif
        }

        await defaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }
}
