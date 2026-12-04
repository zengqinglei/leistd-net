namespace Leistd.Security.AspNetCore.StepUp;

/// <summary>二次验证（step-up）的判定参数。</summary>
public sealed class StepUpOptions
{
    /// <summary>默认配置节。</summary>
    public const string SectionName = "Leistd:Security:StepUp";

    /// <summary>认证中心为多因素认证签发的 <c>acr</c> 值；须与认证中心一致。默认 <c>mfa</c>。</summary>
    public string Acr { get; set; } = "mfa";

    /// <summary>多因素认证在此时长内算作新鲜；默认 15 分钟。</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>为 false 时 <c>RequireFactor=false</c> 的端点只要求已登录；<c>RequireFactor=true</c> 的端点不受影响。默认 true。</summary>
    public bool Enabled { get; set; } = true;
}
