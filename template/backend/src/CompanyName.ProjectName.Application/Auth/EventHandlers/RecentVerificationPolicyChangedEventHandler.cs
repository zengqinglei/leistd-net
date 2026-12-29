#if (LocalIdentity && IncludeNotifications)
using CompanyName.ProjectName.Application.Auth.SecurityAlerts;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Provider;
using CompanyName.ProjectName.Domain.Users.Repositories;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.EventBus.EventHandlers;
using Leistd.Security.Users;
using Leistd.Settings.Definitions;
using Leistd.Settings.Events;

namespace CompanyName.ProjectName.Application.Auth.EventHandlers;

/// <summary>敏感操作二次验证策略被改（含清除）后，提醒本组织其他能管理安全设置的管理员。</summary>
/// <remarks>
/// <para>放宽这组策略的人可能拿着被盗的会话：提醒发给操作者以外的人，本人看到的不算数。</para>
/// <para>收件人是本组织里经角色持有安全设置权限（<see cref="PermissionConstant.Settings.Security"/>）的启用用户，宿主另加超级管理员。</para>
/// <para>设置组件在提交之后分发事件，回滚的写入不发提醒；投递尽力而为（见 <see cref="ISecurityAlertPublisher"/>）。</para>
/// </remarks>
internal sealed class RecentVerificationPolicyChangedEventHandler(
    IRoleRepository roleRepository,
    IUserRepository userRepository,
    IPermissionGrantStore grantStore,
    ISecurityAlertPublisher securityAlerts,
    ICurrentUser currentUser) : IEventHandler<SettingChangedEvent>
{
    public async Task HandleAsync(SettingChangedEvent @event, CancellationToken cancellationToken = default)
    {
        if (@event.Scope != SettingScopes.Tenant ||
            @event.Name is not (SettingConstant.Security.RecentVerificationEnabled or SettingConstant.Security.RecentVerificationWindowMinutes))
        {
            return;
        }

        var roles = await roleRepository.GetListAsync(cancellationToken: cancellationToken);
        var grants = await grantStore.GetGrantsAsync(
            PermissionGrantProviderNames.Role, [.. roles.Select(role => role.Id.ToString())], cancellationToken);
        var roleIds = grants
            .Where(set => set.PermissionNames.Contains(PermissionConstant.Settings.Security))
            .Select(set => Guid.Parse(set.ProviderKey))
            .ToList();
        var operatorId = currentUser.Id;
        var recipients = await userRepository.GetListAsync(
            user => user.IsActive && user.Id != operatorId &&
                    (user.IsSuperAdmin || user.Roles.Any(role => roleIds.Contains(role.RoleId))),
            cancellationToken);
        foreach (var recipient in recipients)
        {
            await securityAlerts.PublishAsync(
                recipient.Id, new SecurityAlert(SecurityAlertKind.RecentVerificationPolicyChanged), cancellationToken);
        }
    }
}
#endif
