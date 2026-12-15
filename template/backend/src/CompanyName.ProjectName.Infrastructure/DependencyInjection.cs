#if (TenantWorkspace && RemoteTokenAuth)
using CompanyName.ProjectName.Domain.Tenants.Abstractions;
using CompanyName.ProjectName.Infrastructure.Workspaces;
#endif
using Leistd.Authorization.EntityFrameworkCore;
#if (IncludeOperationRecords)
using Leistd.OperationRecords.EntityFrameworkCore;
#endif
using Leistd.Settings.EntityFrameworkCore;
#if (LocalIdentity && IncludeMultiTenancy)
using Leistd.MultiTenancy.EntityFrameworkCore;
using Leistd.MultiTenancy.Management.Provisioning;
#endif
using Leistd.BackgroundJobs.EntityFrameworkCore;
using Leistd.Ddd.Infrastructure;
using Leistd.Lock.Redis;
using Leistd.Lock.Redis.Options;
using Leistd.Lock.Memory;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Leistd.UnitOfWork.EntityFrameworkCore.Database;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CompanyName.ProjectName.Infrastructure.Persistence;
using CompanyName.ProjectName.Infrastructure.Persistence.Repositories;
using CompanyName.ProjectName.Domain.Users.Entities;
// StackExchange.Redis 也有 Role 类型
using Role = CompanyName.ProjectName.Domain.Users.Entities.Role;
using Leistd.MultiTenancy;
#if (RemoteTokenAuth && IncludeMultiTenancy)
using Leistd.MultiTenancy.ServiceClient;
#endif
#if (RemoteTokenAuth)
using CompanyName.ProjectName.Domain.Users.Abstractions;
using CompanyName.ProjectName.Infrastructure.AccountPreferences;
using CompanyName.ProjectName.Infrastructure.Settings;
using CompanyName.ProjectName.Infrastructure.Systems;
using CompanyName.ProjectName.Infrastructure.Users;
using CompanyName.ProjectName.Domain.Systems.Abstractions;
using Leistd.ServiceClient.OAuth;
using Leistd.ServiceClient.OAuth.Options;
using Leistd.ServiceClient.Refit;
using Leistd.Settings.ServiceClient;
using System.Globalization;
using Microsoft.Extensions.Http.Resilience;
#endif
#if (RemoteTokenAuth && !LocalIdentity)
using Microsoft.Extensions.Options;
#endif
#if (LocalIdentity && IncludeMultiTenancy)
using CompanyName.ProjectName.Infrastructure.TenantConnections.Provider;
#endif
#if (IncludeNotifications)
using Leistd.Notifications.EntityFrameworkCore;
#endif
#if (IncludeWebhooks)
using Leistd.Webhooks.EntityFrameworkCore;
#endif

#if (LocalIdentity)
using CompanyName.ProjectName.Domain.Shared.Security.PasswordHash;
#endif
#if (Email)
using Leistd.Security.OneTimeCodes;
#endif
#if (LocalIdentity)
using CompanyName.ProjectName.Domain.Auth.Passkeys;
using CompanyName.ProjectName.Infrastructure.Auth.Passkeys;
using Microsoft.Extensions.Options;
using CompanyName.ProjectName.Infrastructure.Shared.Security.PasswordHash;
using Microsoft.AspNetCore.Identity;
#endif

#if (Email)
using Leistd.Email.Smtp;
#endif
#if (OpenIddictServer)
using CompanyName.ProjectName.Domain.Auth.Abstractions;
#endif
#if (ExternalLogin)
using CompanyName.ProjectName.Infrastructure.Auth.OAuth.Options;
#endif
using StackExchange.Redis;
#if (LocalIdentity && IncludeMultiTenancy)
using Leistd.Auditing.EntityFrameworkCore.Interceptors;
#endif
using Leistd.Data.Connections;

#if (IncludeDistributedEvents)
using Leistd.EventBus.EntityFrameworkCore;
#endif

namespace CompanyName.ProjectName.Infrastructure;

/// <summary>提供基础设施层服务注册。</summary>
public static class DependencyInjection
{
    /// <summary>注册基础设施层服务：持久化（见 <see cref="AddPersistenceServices"/>）加上运行期组件、缓存与锁、外部适配器。</summary>
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 相同登记重复调用不重复生效：EF 的上下文选项、Redis 缓存与选项校验器都按调用追加，
        // 重复调用会让拦截器挂两次、校验跑两遍。用本入口自己的标记判定
        if (services.Any(descriptor => descriptor.ServiceType == typeof(InfrastructureRegistrationMarker)))
        {
            return services;
        }

        services.AddSingleton<InfrastructureRegistrationMarker>();
        services.AddPersistenceServices(configuration);
#if (RemoteTokenAuth)
        // 账户偏好只在 API 里用到，迁移作业不注册：它没有用户请求，也不该被偏好客户端的启动校验拦住
        AddIdentityAccountPreferences(services, configuration);
#endif

#if (LocalIdentity && IncludeMultiTenancy)
        // 开通失败的数据库错误翻译：SQLSTATE 表是 PostgreSQL 方言，属本项目的技术适配。
        // 有意覆盖组件按 TryAdd 挂的"不翻译"默认实现；Replace 与组件入口的调用先后无关
        services.Replace(ServiceDescriptor.Singleton<ITenantDatabaseErrorDescriber, PostgresTenantDatabaseErrorDescriber>());
#endif

#if (IncludeNotifications)
        services.AddNotificationsEfCore<MyProjectDbContext>();
        // 旧通知的保留期清理（默认开启：已读 90 天、未读 365 天，配置节 Leistd:Notifications:Retention）
        services.AddNotificationRetention<MyProjectDbContext>();
#endif
#if (IncludeDistributedEvents)
        services.AddDistributedEventBusEfCore<MyProjectDbContext>();
        services.AddDistributedEventRetention<MyProjectDbContext>();
#endif
#if (IncludeWebhooks)
        // 出站 Webhook：发布器与订阅存储、提交后立即投递与兜底扫描（集群任务 webhooks.dispatch）、投递统计。
        // 签名密钥用 Data Protection 加密落库，各副本须共享密钥环
        services.AddWebhooksEfCore<MyProjectDbContext>();
        // 事件、投递与尝试记录的保留期清理（默认开启、保留 62 天，配置节 Leistd:Webhooks:Retention）
        services.AddWebhookRetention<MyProjectDbContext>();
#endif
        services.AddPermissionAuthorizationEfCore<MyProjectDbContext>();
        services.AddSettingsEfCore<MyProjectDbContext>();
#if (IncludeOperationRecords)
        services.AddOperationRecordsEfCore<MyProjectDbContext>();
        // 到期记录搬入归档表。默认关闭：审计表只增不减是安全的默认值，
        // 要启用就得有人显式打开（配置 Leistd:OperationRecords:Retention 或系统设置的「审计」面板）
        services.AddOperationRecordRetention<MyProjectDbContext>();
#endif
        // 集群周期任务的完成水位与业务表同库：多副本同一时段只跑一次
        services.AddBackgroundJobsEfCore<MyProjectDbContext>();
        services.AddMyProjectCacheAndLock(configuration);

#if (LocalIdentity)
        services.AddOptions<PasswordHasherOptions>()
            .Configure(options => options.IterationCount = 220_000)
            .Bind(configuration.GetSection("PasswordHash"))
            .Validate(options => options.IterationCount > 0, "PasswordHash:IterationCount must be greater than 0.")
            .Validate(options => options.CompatibilityMode == PasswordHasherCompatibilityMode.IdentityV3,
                "PasswordHash:CompatibilityMode must be IdentityV3.")
            .ValidateOnStart();
        services.TryAddTransient<IPasswordHasher<object>, PasswordHasher<object>>();
        services.TryAddTransient<IPasswordHasher, IdentityPasswordHasher>();
        // 通行密钥的依赖方是部署值：不配时功能不可用、照常启动；配了就在启动期校验 RP ID 与来源对得上
        services.AddOptions<PasskeyOptions>().BindConfiguration(PasskeyOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PasskeyOptions>, PasskeyOptionsValidator>());
        services.TryAddSingleton<IPasskeyProtocol, Fido2PasskeyProtocol>();
#endif
#if (Email)
        services.AddVerificationCodeDigest();
        services.AddSmtpEmailSender();
#endif

#if (ExternalLogin)
        // 绑定登记了配置变更令牌：宿主级设置改了开关或凭据，监视器随配置重载拿到新值
        services.AddOptions<ExternalAuthOptions>().BindConfiguration(ExternalAuthOptions.SectionName);
#endif

        return services;
    }

    /// <summary>注册分布式缓存与分布式锁：配置了 Redis 时跨进程共享，否则用进程内实现。</summary>
    /// <remarks>
    /// <para><see cref="AddInfrastructureServices"/> 已包含它。只组合部分运行期能力的一次性作业（DbMigrator 的管理员恢复）单独调用：
    /// 它要与 API 里的初始化拿同一把锁，而不需要发信等外部适配器及其启动期校验。</para>
    /// <para>缓存与锁的键前缀都由 <see cref="RedisKeyspaceOptions"/> 派生（缓存 <c>{前缀}</c>、锁 <c>{前缀}lock:</c>），并共用一个 Redis 连接。</para>
    /// <para>进程内实现只在本进程内互斥。多副本 API，以及恢复作业与在线 API 或其他恢复作业同时运行（单副本 API 也是两个进程），
    /// 都要配置同一个 Redis；不配置时由运维串行执行这些作业。</para>
    /// </remarks>
    public static IServiceCollection AddMyProjectCacheAndLock(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 连接串使用 StackExchange.Redis 原生格式（host:port,password=...,ssl=true），原样交给官方解析器。
        var redisConnStr = configuration.GetConnectionString("Redis");

        if (!string.IsNullOrEmpty(redisConnStr))
        {
            var keyPrefix = RedisKeyspaceOptions.Resolve(configuration);
            services.AddMyProjectRedisConnection(redisConnStr);

            services.AddStackExchangeRedisCache(options => options.InstanceName = keyPrefix);
            services.AddOptions<RedisCacheOptions>().Configure<IServiceProvider>((options, provider) =>
                options.ConnectionMultiplexerFactory = () => Task.FromResult(provider.GetRequiredService<IConnectionMultiplexer>()));

            // 先于组件注册登记，组件随后绑定的 Leistd:Lock:Redis 配置节仍可覆盖它
            services.AddOptions<RedisLockOptions>().Configure(options => options.KeyPrefix = keyPrefix + "lock:");
            services.AddRedisDistributedLock(redisConnStr);
        }
        else
        {
            services.AddDistributedMemoryCache();
            services.AddMemoryLocalLock();
        }

        return services;
    }

    /// <summary>登记本应用唯一的 Redis 连接与键前缀选项；缓存、锁与 Data Protection 共用这一个连接。</summary>
    internal static IServiceCollection AddMyProjectRedisConnection(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(connectionString));
        services.AddOptions<RedisKeyspaceOptions>().BindConfiguration(RedisKeyspaceOptions.SectionName);
        return services;
    }

    /// <summary>注册持久化：数据库上下文、租户连接解析与多租户控制库。</summary>
    /// <remarks>
    /// 迁移作业（DbMigrator）只用这一部分：运行期组件（设置、权限、操作记录等）依赖只在 API 里注册的当前用户与权限主体，
    /// 迁移进程注册它们既用不上、也会让开发环境的容器构建期校验失败。
    /// </remarks>
    public static IServiceCollection AddPersistenceServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 迁移作业与 API 都经这里登记上下文；重复调用不重复追加上下文选项（理由同 AddInfrastructureServices）
        if (services.Any(descriptor => descriptor.ServiceType == typeof(PersistenceRegistrationMarker)))
        {
            return services;
        }

        services.AddSingleton<PersistenceRegistrationMarker>();

        // 缺连接串在首次创建上下文时失败并指明键名。API 在接流量之前校验迁移（会创建全部上下文），
        // 因此这个错误发生在启动期，不会变成每个请求一次的 500。
        string RequireConnection(string? connectionString) =>
            string.IsNullOrWhiteSpace(connectionString)
                ? throw new InvalidOperationException(
                    $"No database is configured. Set ConnectionStrings:{ConnectionStringNames.Default}; " +
                    "for local development start deploy/docker-compose.dev.yml (appsettings.Development.json points at it).")
                : connectionString;

        services.AddMemoryCache();
        services.AddMultiTenancyCore();

#if (IncludeMultiTenancy)
#if (RemoteTokenAuth)
        // 远端解析：向 Identity 回源租户连接配置，按 Leistd:MultiTenancy:Routing:CacheLifetime 缓存（默认 10 分钟，
        // 它决定租户改路由前的排空等待，可按环境覆盖）；同租户并发回源合并为一次。
        // 远端存储由框架提供，回源 Identity 经 MapTenantConnectionMachineReads 暴露的机器端点（/internal/v1/tenant-connections）。
        // 客户端名按「服务+用途」命名，与其他 Identity 客户端共用配置节 Leistd:ServiceClients:Identity；裸服务名留给 Identity 自己发布的客户端包。
        services.AddRemoteTenantConnectionResolution();
        var identityClient = services.AddRemoteTenantConnectionStore(
            "IdentityTenantConnections", configSectionPath: "Leistd:ServiceClients:Identity");
        if (HasServiceAuthentication(configuration))
        {
            services.AddServiceAuthentication();
            identityClient.AddClientCredentials(configSectionPath: "Leistd:ServiceClients:Identity");
        }
        identityClient.AddStandardResilienceHandler();
#else
        // 本地解析：直接读本服务的控制库；控制库固定在宿主连接上，不参与租户路由。
        services.AddLocalTenantConnectionResolution<IdentityControlDbContext>(
            options => options.ControlPlaneConnectionStringName = IdentityControlDbContext.ConnectionStringName);
#endif

#endif

#if (LocalIdentity && IncludeMultiTenancy)
        services.AddDbContext<IdentityControlDbContext>((sp, options) =>
        {
            // 控制面不继承 BaseDbContext，必须显式挂载修改和删除审计拦截器。
            options.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());

            var creationContext = DbContextCreationContext.Current;
            void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql) =>
                npgsql.MigrationsHistoryTable(
                    DatabaseSchema.ControlMigrationsHistoryTable, DatabaseSchema.Name);

            if (creationContext?.ExistingConnection is NpgsqlConnection existingConnection)
            {
                options.UseNpgsql(existingConnection, ConfigureNpgsql);
            }
            else
            {
                options.UseNpgsql(
                    RequireConnection(creationContext?.ConnectionString
                        ?? configuration.GetControlPlaneConnectionString()),
                    ConfigureNpgsql);
            }
        });
#endif

#if (OpenIddictServer)
        // OIDC 与控制面同库同 schema，使用独立迁移历史；EF 存储直接注入，不经 Provider 加入工作单元事务。
        // 动态注入的 OIDC 实体不在快照中，因此只在此处抑制模型差异警告。
        services.AddDbContext<OpenIddictDbContext>(options =>
        {
            options.UseNpgsql(RequireConnection(configuration.GetControlPlaneConnectionString()), npgsql =>
                npgsql.MigrationsHistoryTable(
                    OpenIddictDbContext.MigrationsHistoryTable, DatabaseSchema.Name));

            options.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
            options.UseOpenIddict();
        });
        // 服务访问清单的写入在这个上下文的数据库事务里，与同一作用域的 OpenIddict 存储共用连接
        services.TryAddScoped<IOpenIddictStoreTransaction, OpenIddictStoreTransaction>();
#endif

        services.AddDbContext<MyProjectDbContext>(options =>
        {
            var creationContext = DbContextCreationContext.Current;
            void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql)
            {
                npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                npgsql.MigrationsHistoryTable(
                    DatabaseSchema.BusinessMigrationsHistoryTable, DatabaseSchema.Name);
            }

            if (creationContext?.ExistingConnection is NpgsqlConnection existingConnection)
            {
                options.UseNpgsql(existingConnection, ConfigureNpgsql);
            }
            else
            {
                options.UseNpgsql(
                    RequireConnection(creationContext?.ConnectionString
                        ?? configuration.GetConnectionString(ConnectionStringNames.Default)),
                    ConfigureNpgsql);
            }

            // SplitQuery 已处理多集合查询；模型与迁移不一致仍必须失败。
            options.ConfigureWarnings(w => w
                .Ignore(RelationalEventId.MultipleCollectionIncludeWarning));
        });

#if (LocalIdentity && IncludeMultiTenancy)
        // 租户注册表与连接登记的存储；管理用例只在 API 里注册（AddApplicationServices）
        services.AddMultiTenancyEfCore<IdentityControlDbContext>();
#endif

        services.AddDddInfrastructure();

        // 每个注册过的 DbContext 都必须显式接入：漏掉的上下文会逃出租户过滤器闸门，
        // 构建容器时会直接失败。不传选项即"只登记、不注册仓储"。
        // 业务上下文继承 BaseDbContext，登记时同时挂上审计、领域事件与并发标记三个保存拦截器。
        // 自定义仓储一并注册为其聚合的自定义接口与默认仓储接口。
        // 默认仓储按 DbSet 声明登记，聚合子实体（UserRole）不声明 DbSet，因而没有独立仓储
        services.AddDddDbContext<MyProjectDbContext>(options => options
            .AddDefaultRepositories()
            .AddRepository<User, EfCoreUserRepository>()
            .AddRepository<Role, EfCoreRoleRepository>());
#if (LocalIdentity && IncludeMultiTenancy)
        // 控制面上下文的租户注册表经自己的 Store 访问，不需要仓储。
#if (TenantWorkspace)
        services.AddDddDbContext<IdentityControlDbContext>(options => options.AddDefaultRepositories());
#else
        services.AddDddDbContext<IdentityControlDbContext>();
#endif
#endif
#if (OpenIddictServer)
        // OpenIddict 自有实体不是 Leistd 实体，只登记。
        services.AddDddDbContext<OpenIddictDbContext>();
#endif

        return services;
    }

    // 独立标记区分"本入口已注册过"与宿主自行添加的同类服务
    private sealed class InfrastructureRegistrationMarker;

    private sealed class PersistenceRegistrationMarker;
#if (RemoteTokenAuth)

    private static bool HasServiceAuthentication(IConfiguration configuration)
        => configuration.GetSection(ServiceAuthenticationOptions.SectionName).Exists();

    /// <summary>账户偏好归 Identity：读用本服务的机器身份（给收件人产出文本时没有用户令牌），写用 Token Exchange 代表本人。</summary>
    /// <remarks>
    /// 两个命名客户端共用 <c>Leistd:ServiceClients:Identity</c> 的地址：读取的 scope 与租户回源同节，
    /// 写入的 Audience 与 Scope 在其下的 <c>TokenExchange</c>。每个命名客户端只挂一种认证。
    /// 两个都挂标准弹性管道，取得超时与熔断；写入关掉重试，不重放 PATCH，失败时前端提示未能确认保存，由下次读取对齐。
    /// </remarks>
    private static void AddIdentityAccountPreferences(IServiceCollection services, IConfiguration configuration)
    {
        const string identitySection = "Leistd:ServiceClients:Identity";

        services.AddOptions<AccountPreferencesClientOptions>()
            .BindConfiguration(AccountPreferencesClientOptions.SectionName)
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AccountPreferencesClientOptions>, AccountPreferencesClientOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IdentityAccountPreferenceCache>();
        services.TryAddTransient<IIdentityAccountPreferences, IdentityAccountPreferences>();

        var read = services.AddRefitServiceClient<IIdentityAccountPreferencesReadApi, IdentityAccountPreferencesReadClientOptions>(
            "IdentityAccountPreferences", configSectionPath: identitySection);
        var write = services.AddRefitServiceClient<IIdentityAccountPreferencesWriteApi, IdentityAccountPreferencesWriteClientOptions>(
            "IdentityAccountPreferencesUser", configSectionPath: identitySection);
        // 先挂、在外层：时限要包住 Token Exchange 取令牌，Identity 卡在签发阶段也按超时结束
        write.AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
        // 工作负载身份与租户回源共用一份（重复注册幂等）；测试宿主不配置时不挂认证处理器
        if (HasServiceAuthentication(configuration))
        {
            services.AddServiceAuthentication();
            read.AddClientCredentials(configSectionPath: identitySection);
            write.AddTokenExchange(configSectionPath: $"{identitySection}:TokenExchange");
        }

        read.AddStandardResilienceHandler();
        services.AddHybridCache();
        services.TryAddTransient<IIdentitySystemDirectory, IdentitySystemDirectory>();
        var systems = services.AddRefitServiceClient<IIdentitySystemsApi, IdentitySystemsClientOptions>(
            "IdentitySystems", configSectionPath: identitySection);
        if (HasServiceAuthentication(configuration)) systems.AddClientCredentials(configSectionPath: identitySection);
        systems.AddStandardResilienceHandler();
        services.TryAddTransient<IIdentityAdministrator, IdentityAdministrator>();
        var administrators = services.AddRefitServiceClient<IIdentityAdministratorsApi, IdentityAdministratorsClientOptions>(
            "IdentityAdministrators", configSectionPath: identitySection);
        // 超时包含取机器令牌的时间，查询失败后由下次访问重新投影。
        administrators.AddStandardResilienceHandler(options => options.Retry.ShouldHandle = _ => ValueTask.FromResult(false));
        if (HasServiceAuthentication(configuration)) administrators.AddClientCredentials(configSectionPath: identitySection);
        // 二次验证的无因子豁免（实现在 Api 的 IdentitySecondFactorStatus）：查询失败不当作豁免，照常要求二次验证
        var secondFactors = services.AddRefitServiceClient<IIdentitySecondFactorsApi, IdentitySecondFactorsClientOptions>(
            "IdentitySecondFactors", configSectionPath: identitySection);
        secondFactors.AddStandardResilienceHandler();
        if (HasServiceAuthentication(configuration)) secondFactors.AddClientCredentials(configSectionPath: identitySection);
        // 敏感操作二次验证策略归 Identity：经共享设置按租户读取（Api 的 SharedStepUpPolicyProvider），组件自带缓存与旧值。
        // 读不到且没有可用旧值时按兜底值：开启、5 分钟
        var sharedSettings = services.AddSharedSettingsClient<IdentitySharedSettingsOptions>(
            IdentitySharedSettings.Provider,
            shared => shared
                .Add(IdentitySharedSettings.RecentVerificationEnabled, fallback: "true")
                .Add(IdentitySharedSettings.RecentVerificationWindowMinutes,
                    fallback: IdentitySharedSettings.DefaultRecentVerificationWindowMinutes.ToString(CultureInfo.InvariantCulture)),
            configSectionPath: identitySection);
        // 先挂、在外层：时限包住取机器令牌
        sharedSettings.AddStandardResilienceHandler();
        if (HasServiceAuthentication(configuration)) sharedSettings.AddClientCredentials(configSectionPath: identitySection);
#if (TenantWorkspace)
        services.TryAddTransient<IIdentityWorkspaceDirectory,
            IdentityWorkspaceDirectory>();
        var workspace = services.AddRefitServiceClient<IIdentityWorkspacesApi,
            IdentityWorkspacesClientOptions>("IdentityWorkspaces", configSectionPath: identitySection);
        var tenant = services.AddRefitServiceClient<IWorkspaceTenantApi,
            WorkspaceTenantsClientOptions>("WorkspaceTenants", configSectionPath: identitySection);
        workspace.AddStandardResilienceHandler();
        if (HasServiceAuthentication(configuration))
        {
            workspace.AddTokenExchange(configSectionPath: $"{identitySection}:TokenExchange");
            tenant.AddClientCredentials(configSectionPath: identitySection);
        }
        tenant.AddStandardResilienceHandler();
#endif
    }
#endif
}
