#if (LocalIdentity)
using CompanyName.ProjectName.Application.Auth.Policies;
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.Settings.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace CompanyName.ProjectName.Application.Settings.Validators;

/// <summary>改敏感操作二次验证这组设置本身，始终要求近期验证：否则拿到会话的人先关掉开关，再去做本该被拦下的事。</summary>
/// <remarks>
/// 写入与清除都经过这里（设置组件对清除同样调用校验器），不受开关影响。
/// 没有登录主体的进程内写入（初始化、测试夹具）由守卫放行。
/// 守卫按需取：它经安全提醒间接依赖设置管理器，而设置管理器构造时要拿全部校验器，构造期注入会成环。
/// </remarks>
internal sealed class RecentVerificationSettingChangeValidator(
    IServiceProvider serviceProvider) : ISettingValueValidator
{
    public async Task ValidateAsync(SettingValueValidationContext context, CancellationToken cancellationToken = default)
    {
        if (context.Definition.Name is not (SettingConstant.Security.RecentVerificationEnabled
                or SettingConstant.Security.RecentVerificationWindowMinutes))
        {
            return;
        }

        await serviceProvider.GetRequiredService<IReauthenticationGuard>().EnsureRecentAsync(cancellationToken);
    }
}
#endif
