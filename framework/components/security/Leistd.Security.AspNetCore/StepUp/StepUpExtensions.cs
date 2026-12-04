using System.Globalization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Leistd.Security.AspNetCore.StepUp;

/// <summary>二次验证的端点标注与回应零件。</summary>
public static class StepUpExtensions
{
    /// <summary>Minimal API 端点要求已登录且近期完成过多因素认证，等同 <see cref="RequireStepUpAttribute"/>。</summary>
    public static TBuilder RequireStepUp<TBuilder>(this TBuilder builder, bool requireFactor = false)
        where TBuilder : IEndpointConventionBuilder
        => builder.RequireAuthorization(new RequireStepUpAttribute { RequireFactor = requireFactor });

    /// <summary>授权被拒且未满足的要求只有二次验证时，返回回应参数；其余情形（缺权限、未登录等）返回 null，按原规则回应。</summary>
    /// <remarks>在宿主的 <c>IAuthorizationMiddlewareResultHandler</c> 里调用：浏览器会话按 <see cref="StepUpChallenge.ErrorCode"/>
    /// 回 403，Bearer 调用方用 <see cref="ChallengeStepUpAsync"/>。</remarks>
    public static StepUpChallenge? FindStepUpChallenge(this HttpContext context, PolicyAuthorizationResult result)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Forbidden || result.AuthorizationFailure is not { FailCalled: false } failure) return null;
        if (!failure.FailedRequirements.Any() || !failure.FailedRequirements.All(requirement => requirement is StepUpRequirement)) return null;
        return context.Items.TryGetValue(StepUpAuthorizationHandler.ChallengeKey, out var value) ? value as StepUpChallenge : null;
    }

    /// <summary>按 RFC 9470 写出 Bearer 调用方的挑战：401 与 <c>WWW-Authenticate</c>。</summary>
    public static Task ChallengeStepUpAsync(this HttpContext context, StepUpChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(challenge);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers[HeaderNames.WWWAuthenticate] = string.Create(CultureInfo.InvariantCulture,
            $"Bearer error=\"insufficient_user_authentication\", error_description=\"A different authentication level is required\", acr_values=\"{challenge.Acr}\", max_age={(long)challenge.MaxAge.TotalSeconds}");
        return Task.CompletedTask;
    }
}
