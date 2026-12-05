#if (RemoteTokenAuth)
using CompanyName.ProjectName.Infrastructure.Settings;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Settings.ServiceClient.Reading;
using System.Globalization;

namespace CompanyName.ProjectName.Api.Auth.Authorization;

/// <summary>二次验证策略取自 Identity 的「敏感操作二次验证」设置（共享设置，按当前租户），本服务不另设一份。</summary>
/// <remarks>
/// <para>工作区请求按工作区租户读，宿主请求读 <c>host</c>；Identity 改了，新鲜期（<c>FreshFor</c>，默认 1 分钟）过后生效。</para>
/// <para>读取失败沿用共享设置组件的约定：Identity 暂不可达时用缓存的旧值（最长 <c>MaxStaleness</c>），
/// 没有可用的旧值时用登记的兜底值（开启、5 分钟）。有效期不在 Identity 的值域内时同样取 5 分钟。</para>
/// <para>作用域服务：<see cref="ISharedSettingReader"/> 按调用方作用域的当前租户读取，因此替换框架默认的单例实现。</para>
/// </remarks>
internal sealed class SharedStepUpPolicyProvider(ISharedSettingReader reader) : IStepUpPolicyProvider
{
    private const int MinWindowMinutes = 1;
    private const int MaxWindowMinutes = 60;

    public async Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await reader.GetAsync(IdentitySharedSettings.Provider, IdentitySharedSettings.RecentVerificationEnabled, cancellationToken);
        var window = await reader.GetAsync(IdentitySharedSettings.Provider, IdentitySharedSettings.RecentVerificationWindowMinutes, cancellationToken);
        var minutes = int.TryParse(window.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                      && value is >= MinWindowMinutes and <= MaxWindowMinutes
            ? value
            : IdentitySharedSettings.DefaultRecentVerificationWindowMinutes;
        // 开关读不懂时按开启：二次验证的兜底取更严的一侧
        return new StepUpPolicy(!bool.TryParse(enabled.Value, out var on) || on, TimeSpan.FromMinutes(minutes));
    }
}
#endif
