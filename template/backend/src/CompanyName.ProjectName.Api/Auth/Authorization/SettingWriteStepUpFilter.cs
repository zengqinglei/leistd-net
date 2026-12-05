#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Settings.AspNetCore.Endpoints;
using Leistd.Settings.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>写系统设置要求近期多因素认证；改敏感操作二次验证这组设置本身时不受开关影响、也不给无因子豁免。</summary>
/// <remarks>
/// <para>判定要看写的是哪一项，只能在参数绑定之后做，所以是端点过滤器而不是端点上的 <c>[RequireStepUp]</c>。
/// 一次写入只判一次：普通设置按 <c>RequireFactor = false</c>（开关关闭或本人没有第二因子时放行），
/// 这两项按 <c>RequireFactor = true</c>，否则拿到会话的人先关掉开关就绕过了它。</para>
/// <para>不满足时与授权阶段的二次验证同一种回应（见 <see cref="ApiAuthorizationResultHandler"/>）：
/// 带 <c>Authorization</c> 头的调用方收到 RFC 9470 的 401，浏览器会话收到 <c>Security:StepUpRequired</c> 的 403。</para>
/// </remarks>
internal sealed class SettingWriteStepUpFilter(IAuthorizationService authorizationService) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        if (httpContext.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName != SettingEndpoints.SetForCurrentTenantName ||
            context.Arguments.OfType<SetSettingInputDto>().FirstOrDefault() is not { } input)
        {
            return await next(context);
        }

        var requireFactor = input.Name is SettingConstant.Security.RecentVerificationEnabled
            or SettingConstant.Security.RecentVerificationWindowMinutes;
        var result = await authorizationService.AuthorizeAsync(httpContext.User, httpContext, [new StepUpRequirement(requireFactor)]);
        if (result.Succeeded)
        {
            return await next(context);
        }

        return await ApiAuthorizationResultHandler.RespondToStepUpAsync(httpContext, PolicyAuthorizationResult.Forbid(result.Failure))
            ? Results.Empty
            : Results.Forbid();
    }
}
#endif
