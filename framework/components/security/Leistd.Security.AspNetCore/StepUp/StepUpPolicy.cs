namespace Leistd.Security.AspNetCore.StepUp;

/// <summary>当前请求适用的二次验证策略。</summary>
/// <remarks>
/// <see cref="MaxAge"/> 向上取到整秒：资源侧判定、OIDC 挑战的 <c>max_age</c> 与 RFC 9470 挑战头都只用这一个值，
/// 不能各自取整（ASP.NET Core 序列化 <c>max_age</c> 时向下取整，0.5 秒会变成要求重新登录的 0）。
/// </remarks>
public sealed record StepUpPolicy
{
    /// <summary>创建策略。</summary>
    /// <param name="enabled">为 false 时不要求第二因子的端点放行。</param>
    /// <param name="maxAge">多因素认证保持新鲜的时长，须为正。</param>
    public StepUpPolicy(bool enabled, TimeSpan maxAge)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxAge, TimeSpan.Zero);
        Enabled = enabled;
        MaxAge = TimeSpan.FromSeconds(Math.Ceiling(maxAge.TotalSeconds));
    }

    /// <summary>为 false 时不要求第二因子的端点放行。</summary>
    public bool Enabled { get; }

    /// <summary>多因素认证保持新鲜的时长，整秒。</summary>
    public TimeSpan MaxAge { get; }
}

/// <summary>提供当前请求适用的二次验证策略。</summary>
/// <remarks>默认实现读 <see cref="StepUpOptions"/>；需要按租户取值（例如读认证中心签进访问令牌的声明）时由宿主替换。</remarks>
public interface IStepUpPolicyProvider
{
    /// <summary>取当前请求适用的策略。</summary>
    Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default);
}

/// <summary>查询用户当前是否已有第二因子，用于无因子豁免。</summary>
/// <remarks>默认实现一律返回 true（不豁免）；需要豁免时由宿主实现，例如读认证中心签进访问令牌的因子状态，状态缺失时返回 true。</remarks>
public interface ISecondFactorStatus
{
    /// <summary>该用户当前是否已启用至少一种第二因子。</summary>
    Task<bool> HasSecondFactorAsync(System.Security.Claims.ClaimsPrincipal user, CancellationToken cancellationToken = default);
}
