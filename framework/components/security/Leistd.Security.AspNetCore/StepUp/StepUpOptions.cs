namespace Leistd.Security.AspNetCore.StepUp;

/// <summary>二次验证（step-up）的判定参数。</summary>
/// <remarks>
/// 不绑定配置节，只经 <c>AddStepUp(configure)</c> 委托设置；不要在 appsettings 写 <c>Leistd:Security:StepUp</c>。
/// 按租户的开关与有效期由宿主替换 <see cref="IStepUpPolicyProvider"/> 提供。
/// </remarks>
public sealed class StepUpOptions
{
    /// <summary>认证中心为多因素认证签发的 <c>acr</c> 值；默认 <c>mfa</c>。</summary>
    /// <remarks>认证中心与资源服务之间的协议常量：两端都用框架默认值；只在对接取值不同的非 Leistd 认证中心时在代码里覆盖。</remarks>
    public string Acr { get; set; } = "mfa";

    /// <summary>多因素认证在此时长内算作新鲜；默认 15 分钟。</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>为 false 时 <c>RequireFactor=false</c> 的端点只要求已登录；<c>RequireFactor=true</c> 的端点不受影响。默认 true。</summary>
    public bool Enabled { get; set; } = true;
}
