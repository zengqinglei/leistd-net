#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Settings.Provider;

namespace CompanyName.ProjectName.Application.Settings.Options;

/// <summary>敏感操作二次验证两项设置的部署基线，由 Api 组合根按部署配置 <c>Leistd:Security:StepUp</c> 设置。</summary>
/// <remarks>
/// 设置页显示的默认值、运行时读到的未设置值与清除后的回落值都取这里，三处同一来源。
/// 部署没有显式配置有效期时为 <see cref="SettingConstant.Security.DefaultRecentVerificationWindowMinutes"/> 分钟。
/// 启动期基线：设置定义在进程内只构建一次，改了要重启各实例。
/// </remarks>
public sealed class RecentVerificationDefaultsOptions
{
    /// <summary>管理他人的敏感操作是否要求近期验证。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>有效期（分钟），在设置的值域内。</summary>
    public int WindowMinutes { get; set; } = SettingConstant.Security.DefaultRecentVerificationWindowMinutes;
}
#endif
