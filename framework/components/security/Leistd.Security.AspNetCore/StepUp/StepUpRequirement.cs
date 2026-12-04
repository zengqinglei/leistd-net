using Microsoft.AspNetCore.Authorization;

namespace Leistd.Security.AspNetCore.StepUp;

/// <summary>要求近期完成过多因素认证。</summary>
/// <param name="RequireFactor">为 true 时没有第二因子的用户也不豁免（如资金类操作）。</param>
public sealed record StepUpRequirement(bool RequireFactor) : IAuthorizationRequirement;

/// <summary>标注端点要求已登录且近期完成过多因素认证。</summary>
/// <remarks>
/// 本身就是 <see cref="AuthorizeAttribute"/>：未登录按原规则质询；与其他 <c>[Authorize(Policy = ...)]</c> 叠加时
/// 各要求同时生效。不满足时怎样回应见 <see cref="StepUpExtensions.FindStepUpChallenge"/>。
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireStepUpAttribute : AuthorizeAttribute, IAuthorizationRequirementData
{
    /// <summary>为 true 时没有第二因子的用户也不豁免；默认 false。</summary>
    public bool RequireFactor { get; set; }

    /// <inheritdoc />
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new StepUpRequirement(RequireFactor)];
}

/// <summary>二次验证不满足时宿主回应所需的参数。</summary>
/// <param name="ErrorCode">浏览器会话回应用的错误码。</param>
/// <param name="Acr">要求的 <c>acr</c> 值。</param>
/// <param name="MaxAge">要求的新鲜度（整秒）。</param>
public sealed record StepUpChallenge(string ErrorCode, string Acr, TimeSpan MaxAge);
