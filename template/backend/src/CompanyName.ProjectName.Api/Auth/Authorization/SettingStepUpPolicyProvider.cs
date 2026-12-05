#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Settings.Options;
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.MultiTenancy.Context;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Settings.Resolution;
using Microsoft.Extensions.Options;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证策略取自本服务的系统设置（敏感操作二次验证两项），改了下一次判定即生效，不用重启。</summary>
/// <remarks>
/// <para>两项是进程级设置：显式切到宿主上下文读取，租户请求的判定与 OIDC 登录入口的 <c>max_age</c> 读到同一份值；
/// 在租户上下文里直接读进程级设置会抛 <c>HostScopeUnavailableException</c>。</para>
/// <para>作用域服务：设置读取（<see cref="ISettingProvider"/>）是作用域的，因此替换框架默认的单例实现。
/// 部署配置 <c>Leistd:Security:StepUp</c> 只作为这两项的默认值（见 <see cref="RecentVerificationDefaultsOptions"/>）；
/// 库里的有效期越界时回到同一个默认值。</para>
/// </remarks>
internal sealed class SettingStepUpPolicyProvider(
    ISettingProvider settingProvider,
    ICurrentTenant currentTenant,
    IOptions<RecentVerificationDefaultsOptions> defaults) : IStepUpPolicyProvider
{
    public async Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default)
    {
        using (currentTenant.Change(null))
        {
            var enabled = await settingProvider.GetAsync<bool>(SettingConstant.Security.RecentVerificationEnabled, cancellationToken);
            var minutes = await settingProvider.GetAsync<int>(SettingConstant.Security.RecentVerificationWindowMinutes, cancellationToken);
            if (minutes is < SettingConstant.Security.MinRecentVerificationWindowMinutes
                or > SettingConstant.Security.MaxRecentVerificationWindowMinutes)
            {
                minutes = defaults.Value.WindowMinutes;
            }

            return new StepUpPolicy(enabled, TimeSpan.FromMinutes(minutes));
        }
    }
}
#endif
