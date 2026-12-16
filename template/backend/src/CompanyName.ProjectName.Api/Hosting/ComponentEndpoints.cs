using CompanyName.ProjectName.Api.Auth.Authorization;
#if (LocalIdentity && IncludeMultiTenancy)
using CompanyName.ProjectName.Application.Tenants.Dtos;
using Leistd.MultiTenancy.AspNetCore.Endpoints;
#endif
using CompanyName.ProjectName.Application.OperationRecords.Provider;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.Authorization.AspNetCore.Endpoints;
using Leistd.Authorization.Constants;
#if (IncludeNotifications)
using Leistd.Notifications.AspNetCore.Endpoints;
#endif
using Leistd.OperationRecords.AspNetCore.Attributes;
#if (LocalIdentity)
using CompanyName.ProjectName.Application.Auth.AppServices;
#endif
#if (RemoteTokenAuth)
using Leistd.Security.AspNetCore.StepUp;
using Microsoft.AspNetCore.Authorization;
#endif
#if (IncludeOperationRecords)
using Leistd.OperationRecords.AspNetCore.Endpoints;
#endif
using Leistd.Settings.AspNetCore.Endpoints;
#if (IncludeWebhooks)
using Leistd.Webhooks.AspNetCore.Endpoints;
#endif

#if (IncludeDistributedEvents)
using Leistd.EventBus.AspNetCore.Endpoints;
#endif

namespace CompanyName.ProjectName.Api.Hosting;

/// <summary>组件自带的 HTTP 端点：本项目只给前缀、授权策略与个别端点的附加元数据。</summary>
/// <remarks>
/// <para>业务动作（发信测试、模拟登录）由控制器提供，与组件端点共用前缀，路由不重叠。</para>
/// <para>个别端点要追加元数据时按组件公开的端点名定位（<see cref="WithMetadataOn{TBuilder}"/>），
/// 不改组件、不复制端点。</para>
/// </remarks>
public static class ComponentEndpoints
{
    /// <summary>映射本项目用到的组件端点。</summary>
    /// <param name="app">应用。</param>
    public static WebApplication MapComponentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        api.MapGroup("settings")
            .MapSettings(options =>
            {
                options.AccessPolicy = ApiPolicies.CurrentUser;
                options.TenantWritePolicy = PermissionConstant.Settings.Default;
                foreach (var (group, permission) in SettingGroupPermissions.All)
                {
                    options.GroupPolicies[group] = permission;
                }
            })
#if (LocalIdentity)
            // 界面启动就要读：受限会话（要求两步验证而本人未启用）也得能渲染出两步验证设置页
            .WithMetadataOn(SettingEndpoints.GetName, new AllowDuringTwoFactorSetupAttribute())
#endif
#if (RemoteTokenAuth)
            // 写入端点只登记了设置权限的命名策略；显式叠加「当前用户」，本服务停用的成员照常带 User:* 错误码拒绝
            .WithMetadataOn(SettingEndpoints.SetForCurrentTenantName, new AuthorizeAttribute(ApiPolicies.CurrentUser))
#endif
            // 只有敏感设置（安全策略、外部连接、机密值，见 SensitiveSettings）的写入与清除要求近期验证，日常设置不要求；
            // 看请求体里的设置名才知道，因此是写入端点上的过滤器，不是授权元数据
            .AddEndpointFilter(SensitiveSettingVerification.InvokeAsync)
            ;
#if (OpenIddictServer)

        // 共享给其他服务只读的租户设置（IsShared，如敏感操作二次验证策略）：资源服务以机器身份按租户读取。
        // 与其他机器端点一样只在签发令牌的形态下映射、挂在 /internal/v1 下
        app.MapGroup("/internal/v1/shared-settings").MapSharedSettings(options => options.Policy = ApiPolicies.IdentityMachine);
#endif

        api.MapGroup("permissions")
            .MapPermissionManagement(options =>
            {
                options.CurrentPolicy = ApiPolicies.CurrentUser;
                // 权限树只为授予而读，能配置角色权限的人才需要它；不另设「查看权限目录」权限
                options.DefinitionsPolicy = PermissionConstant.Roles.ManagePermissions;
                options.GrantPolicies[PermissionGrantProviderNames.Role] = PermissionConstant.Roles.ManagePermissions;
            })
#if (LocalIdentity)
            .WithMetadataOn(PermissionManagementEndpoints.GetCurrentName, new AllowDuringTwoFactorSetupAttribute())
            // 角色授权替换是管理他人的敏感操作：与角色、用户管理同一判定（开关关闭时放行）
            .AddEndpointFilter(async (context, next) =>
            {
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ==
                    PermissionManagementEndpoints.ReplaceGrantsName(PermissionGrantProviderNames.Role))
                {
                    await context.HttpContext.RequestServices.GetRequiredService<IAuthAppService>()
                        .EnsureRecentVerificationForOthersAsync(context.HttpContext.RequestAborted);
                }

                return await next(context);
            })
#endif
#if (RemoteTokenAuth)
            // 角色授权替换是管理他人的敏感操作：要求近期多因素认证，受开关控制
            .WithMetadataOn(PermissionManagementEndpoints.ReplaceGrantsName(PermissionGrantProviderNames.Role), new RequireStepUpAttribute())
#endif
            // 授权阶段被拒也要留痕；目标标识拼成 "Role/{roleId}"，与成功路径写下的逐字一致，按目标检索才查得全
            .WithMetadataOn(
                PermissionManagementEndpoints.ReplaceGrantsName(PermissionGrantProviderNames.Role),
                new OperationRecordActionAttribute(OperationRecordActions.PermissionGrantsReplaced, "providerKey")
                {
                    TargetIdPrefix = PermissionGrantProviderNames.Role + "/"
                });

#if (IncludeOperationRecords)
        // 导出与查看分开授权：整批带离系统的影响面与在线翻页不是一个量级；导出本身也留痕
        api.MapGroup("operation-records").MapOperationRecords(options =>
        {
            options.ReadPolicy = PermissionConstant.OperationRecords.Default;
            options.ExportPolicy = PermissionConstant.OperationRecords.Export;
            options.ExportAction = OperationRecordActions.OperationRecordsExported;
        });
#endif
#if (IncludeWebhooks)

        // 订阅的写操作留痕：成功记录由订阅变更事件的处理器在提交后写（见 WebhookSubscriptionChangedAuditHandler），
        // 被拒与业务拒绝由端点上的动作码补记失败。测试事件与手动重发不改变"谁能收到、凭什么验签"，不记
        api.MapGroup("outbound-webhooks")
            .MapWebhooks(options =>
            {
                options.ReadPolicy = PermissionConstant.Webhooks.Default;
                options.ManagePolicy = PermissionConstant.Webhooks.Manage;
            })
            .WithMetadataOn(WebhookEndpoints.CreateSubscriptionName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionCreated))
            .WithMetadataOn(WebhookEndpoints.UpdateSubscriptionName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionUpdated, "id"))
            .WithMetadataOn(WebhookEndpoints.DeleteSubscriptionName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionDeleted, "id"))
            .WithMetadataOn(WebhookEndpoints.RotateSecretName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionSecretRotated, "id"))
            .WithMetadataOn(WebhookEndpoints.EnableSubscriptionName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionEnabled, "id"))
            .WithMetadataOn(WebhookEndpoints.DisableSubscriptionName,
                new OperationRecordActionAttribute(OperationRecordActions.WebhookSubscriptionDisabled, "id"));
#endif
#if (IncludeNotifications)

        api.MapGroup("notifications").MapNotifications(options => options.AccessPolicy = ApiPolicies.CurrentUser);
#endif
#if (LocalIdentity && IncludeMultiTenancy)

        // 租户管理是宿主侧能力：权限声明为 Host 侧别，租户上下文内任何主体都无法通过检查
        api.MapGroup("tenants").MapTenantManagement<CreateTenantWithAdminInputDto>(options =>
        {
            options.ReadPolicy = PermissionConstant.Tenants.Default;
            options.CreatePolicy = PermissionConstant.Tenants.Create;
            options.UpdatePolicy = PermissionConstant.Tenants.Update;
            options.DeletePolicy = PermissionConstant.Tenants.Delete;
        });

        // 登录前的匿名租户发现（by-host、by-email-domain）与管理端点同属 tenants 资源，单独映射以显式放行匿名
        api.MapGroup("tenants").MapTenantDiscovery();

        api.MapGroup("tenant-connections").MapTenantConnections(options => options.ManagePolicy = PermissionConstant.Tenants.Update);
#if (OpenIddictServer)

        // 机器端点只在签发令牌的形态下映射：不签发令牌时不可能存在机器主体，永远无人可用的内部端点只是攻击面。
        // 挂在 /internal/v1 下，入口不转发这个前缀（部署 README「对外暴露」）
        app.MapGroup("/internal/v1/tenant-connections").MapTenantConnectionMachineReads(options =>
        {
            options.RuntimeReadPolicy = ApiPolicies.IdentityMachine;
            options.MigrationReadPolicy = ApiPolicies.IdentityMachine;
        });
#endif
#endif

#if (IncludeDistributedEvents)
        api.MapGroup("distributed-events")
            .MapDistributedEvents(options =>
            {
                options.ReadPolicy = PermissionConstant.DistributedEvents.Default;
                options.ManagePolicy = PermissionConstant.DistributedEvents.Manage;
            })
            .WithMetadataOn(DistributedEventEndpoints.RedeliverName,
                new OperationRecordActionAttribute(OperationRecordActions.DistributedEventRedelivered))
            .WithMetadataOn(DistributedEventEndpoints.ReplayName,
                new OperationRecordActionAttribute(OperationRecordActions.DistributedEventReplayed))
            .WithMetadataOn(DistributedEventEndpoints.RedecodeName,
                new OperationRecordActionAttribute(OperationRecordActions.DistributedEventRedecoded))
            .WithMetadataOn(DistributedEventEndpoints.DiscardName,
                new OperationRecordActionAttribute(OperationRecordActions.DistributedEventDiscarded));
#endif

        return app;
    }

    // 按组件公开的端点名给个别端点追加元数据；Finally 在端点自己的约定之后执行，端点名此时已经在元数据里
    private static TBuilder WithMetadataOn<TBuilder>(this TBuilder builder, string endpointName, params object[] metadata)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.Finally(endpoint =>
        {
            if (endpoint.Metadata.OfType<IEndpointNameMetadata>().Any(name => name.EndpointName == endpointName))
            {
                foreach (var item in metadata)
                {
                    endpoint.Metadata.Add(item);
                }
            }
        });
        return builder;
    }
}
