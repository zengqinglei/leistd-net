#if (RemoteTokenAuth)
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.MultiTenancy.Context;
using Leistd.Security.Claims;
using Leistd.Security.Errors;
using Leistd.Settings.Definitions;
using Leistd.Settings.Management;
using Leistd.UnitOfWork;
using CompanyName.ProjectName.Infrastructure.Users;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
#if (IncludeNotifications)
using System.Collections.Concurrent;
using CompanyName.ProjectName.Application.Auth.SecurityAlerts;
using CompanyName.ProjectName.Domain.Users.Entities;
using CompanyName.ProjectName.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;
#endif

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>资源服务的二次验证：管理端点在授权阶段、系统设置写入在绑定后判定，开关与有效期取宿主级设置，按调用方式回应。</summary>
public sealed class ResourceStepUpTests
{
    private const string Issuer = "https://identity.test/";
    private const string Audience = "resource-api";

    [Fact]
    public async Task A_browser_session_without_recent_multi_factor_gets_the_step_up_code()
    {
        var queried = new List<(string Tenant, Guid UserId)>();
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, true, queried);
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId);
        using (var me = await session.Client.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
        // 无因子豁免按本人所在租户查询 Identity
        Assert.Equal((tenantId?.ToString() ?? "host", subjectId), Assert.Single(queried));
    }

#if (TenantWorkspace)
    [Fact]
    public async Task A_workspace_member_is_looked_up_by_the_host_account_that_signed_in()
    {
        var queried = new List<(string Tenant, Guid UserId)>();
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, true, queried);
        var memberId = Guid.CreateVersion7();
        var homeId = Guid.CreateVersion7();
        var tenantId = Guid.NewGuid();
        await GrantAsync(host.Services, tenantId, memberId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, memberId, tenantId);
        session.Client.DefaultRequestHeaders.Add("X-Project-Test-Home", homeId.ToString());

        using var response = await ReplaceRolesAsync(session.Client, memberId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(("host", homeId), Assert.Single(queried));
    }

#endif
    [Fact]
    public async Task Missing_the_permission_is_a_plain_forbidden_without_a_step_up_challenge()
    {
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, true);
        var subjectId = Guid.CreateVersion7();
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, ProjectWebApplicationFactory.NewTenantId());

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(SecurityErrorCodes.StepUpRequired, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_without_a_second_factor_is_exempt()
    {
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, false);
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId);
        using (var me = await session.Client.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    // 查询失败按"有第二因子"处理：照常挑战（403 带码），不豁免，也不答 5xx——否则改错的服务连接再也存不回去
    public async Task A_failed_second_factor_lookup_is_not_treated_as_exempt_and_still_challenges()
    {
        using var factory = new ProjectWebApplicationFactory();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IIdentitySecondFactorsApi>(new StubIdentitySecondFactorsApi(
                (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))))));
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId);

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_bearer_caller_gets_the_rfc_9470_challenge_and_passes_after_multi_factor()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = WithSecondFactor(production, true).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                options.Configuration.SigningKeys.Add(key);
            })));
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        // 有效期是宿主级设置：租户请求的挑战按宿主设的 2 分钟给出 max_age
        await SetHostSettingAsync(host.Services, SettingConstant.Security.RecentVerificationWindowMinutes, "2");

        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId, acr: null));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var challenged = await ReplaceRolesAsync(singleFactor, subjectId))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.Equal(
                "Bearer error=\"insufficient_user_authentication\", error_description=\"A different authentication level is required\", acr_values=\"mfa\", max_age=120",
                Assert.Single(challenged.Headers.WwwAuthenticate).ToString());
        }

        using var multiFactor = Bearer(host, Token(key, subjectId, tenantId, acr: "mfa"));
        using var allowed = await ReplaceRolesAsync(multiFactor, subjectId);
        Assert.True(allowed.IsSuccessStatusCode, await allowed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_bearer_token_carrying_home_sub_is_looked_up_by_the_host_account_and_a_machine_token_is_a_plain_forbidden()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        var queried = new List<(string Tenant, Guid UserId)>();
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = WithSecondFactor(production, true, queried).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                options.Configuration.SigningKeys.Add(key);
            })));
        var memberId = Guid.CreateVersion7();
        var homeId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, memberId, PermissionConstant.Users.ManageRoles);

        // 上游工作区交换来的令牌：本服务没有工作区功能也按完成认证的宿主账号查询
        using var exchanged = Bearer(host, Token(key, memberId.ToString(), tenantId, acr: null, homeUserId: homeId));
        using (var challenged = await ReplaceRolesAsync(exchanged, memberId))
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
        Assert.Equal(("host", homeId), Assert.Single(queried));

        // 机器主体没有用户标识：不查 Identity、不豁免，由其余授权要求按原规则拒绝
        using var machine = Bearer(host, Token(key, "client:orders-machine", tenantId, acr: null));
        using var forbidden = await ReplaceRolesAsync(machine, memberId);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Single(queried);
    }

    /// <summary>系统设置的写入端点要求近期多因素认证；读取不受影响，分组照常可管理（界面不会提前藏起设置）。</summary>
    [Fact]
    public async Task Writing_system_settings_requires_step_up_while_reading_them_does_not()
    {
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, true);
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId: null);
        using (var me = await session.Client.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using (var read = await session.Client.GetAsync("/api/v1/settings"))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var settings = await read.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(settings.EnumerateArray()
                .Single(setting => setting.GetProperty("name").GetString() == SettingConstant.ServiceConnections.ClientId)
                .GetProperty("canManage").GetBoolean());
        }

        using var response = await WriteSettingAsync(session.Client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_bearer_settings_write_gets_the_rfc_9470_challenge_and_passes_after_multi_factor()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = WithSecondFactor(production, true).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                options.Configuration.SigningKeys.Add(key);
            })));
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);

        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: null));
        using (var read = await singleFactor.GetAsync("/api/v1/settings"))
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using (var challenged = await WriteSettingAsync(singleFactor))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.Contains("error=\"insufficient_user_authentication\"", Assert.Single(challenged.Headers.WwwAuthenticate).ToString());
        }

        using var multiFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: "mfa"));
        using var allowed = await WriteSettingAsync(multiFactor);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
    }

    /// <summary>
    /// 敏感操作二次验证这两项的写入（含清除）不受开关影响、也不给无因子豁免；同一次写入只判一次：
    /// 普通设置对没有第二因子的人照常豁免，多因素会话直接保存。
    /// </summary>
    [Fact]
    public async Task Writing_the_step_up_settings_always_requires_multi_factor()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = WithSecondFactor(production, false).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                options.Configuration.SigningKeys.Add(key);
            })));
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Settings.Security);
        await SetHostSettingAsync(host.Services, SettingConstant.Security.RecentVerificationEnabled, "false");

        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: null));
        using (var ordinary = await WriteSettingAsync(singleFactor))
            Assert.Equal(HttpStatusCode.NoContent, ordinary.StatusCode);
        foreach (var value in new[] { "true", null })
        {
            using var challenged = await singleFactor.PutAsJsonAsync("/api/v1/settings/current-tenant",
                new { name = SettingConstant.Security.RecentVerificationEnabled, value });
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
        }

        using var multiFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: "mfa"));
        using var saved = await multiFactor.PutAsJsonAsync("/api/v1/settings/current-tenant",
            new { name = SettingConstant.Security.RecentVerificationWindowMinutes, value = "10" });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
    }

#if (IncludeNotifications)
    /// <summary>改这组宿主级策略后，本服务宿主里的其他管理员收到安全提醒，操作者本人不收。</summary>
    [Fact]
    public async Task Changing_the_step_up_settings_alerts_the_other_host_administrators()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        var alerts = new ConcurrentQueue<(Guid UserId, SecurityAlertKind Kind)>();
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = WithSecondFactor(production, true).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services =>
            {
                services.Configure<OpenIddictValidationOptions>(options =>
                {
                    options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                    options.Configuration.SigningKeys.Add(key);
                });
                services.Replace(ServiceDescriptor.Transient<ISecurityAlertPublisher>(_ => new RecordingAlerts(alerts)));
            }));
        var actorId = Guid.CreateVersion7();
        var otherId = Guid.CreateVersion7();
        await AddHostAdministratorAsync(host.Services, actorId);
        await AddHostAdministratorAsync(host.Services, otherId);
        await GrantSettingsAsync(host.Services, actorId);
        await GrantAsync(host.Services, null, actorId, PermissionConstant.Settings.Security);

        using var multiFactor = Bearer(host, Token(key, actorId, tenantId: null, acr: "mfa"));
        using var saved = await multiFactor.PutAsJsonAsync("/api/v1/settings/current-tenant",
            new { name = SettingConstant.Security.RecentVerificationWindowMinutes, value = "10" });

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var received = alerts.Where(alert => alert.Kind == SecurityAlertKind.RecentVerificationPolicyChanged).ToList();
        Assert.Contains((otherId, SecurityAlertKind.RecentVerificationPolicyChanged), received);
        Assert.DoesNotContain(received, alert => alert.UserId == actorId);
    }

    private static async Task AddHostAdministratorAsync(IServiceProvider services, Guid subjectId)
    {
        await using var scope = services.CreateAsyncScope();
        using var host = scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(null);
        var db = scope.ServiceProvider.GetRequiredService<MyProjectDbContext>();
        var user = new User(subjectId, $"admin-{subjectId:N}", $"{subjectId:N}@example.test");
        user.MarkAsSuperAdmin();
        db.Add(user);
        await db.SaveChangesAsync();
    }

    private sealed class RecordingAlerts(ConcurrentQueue<(Guid UserId, SecurityAlertKind Kind)> log) : ISecurityAlertPublisher
    {
        public Task PublishAsync(Guid userId, SecurityAlert alert, CancellationToken cancellationToken = default)
        {
            log.Enqueue((userId, alert.Kind));
            return Task.CompletedTask;
        }
    }

#endif
    /// <summary>写一项宿主级设置（资源服务的敏感操作二次验证两项是宿主级）。</summary>
    internal static async Task SetHostSettingAsync(IServiceProvider services, string name, string value)
    {
        await using var scope = services.CreateAsyncScope();
        using var host = scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(null);
        using var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWorkManager>().Begin(requiresNew: true);
        await scope.ServiceProvider.GetRequiredService<ISettingManager>().SetAsync(name, value, SettingScopes.Host);
        await unitOfWork.CompleteAsync();
    }

    private static Task<HttpResponseMessage> WriteSettingAsync(HttpClient client) =>
        client.PutAsJsonAsync("/api/v1/settings/current-tenant",
            new { name = SettingConstant.ServiceConnections.ClientId, value = "rotated-worker" });

    // 宿主主体：系统设置入口与服务连接分组（侧别 Host）
    private static async Task GrantSettingsAsync(IServiceProvider services, Guid subjectId)
    {
        await GrantAsync(services, null, subjectId, PermissionConstant.Settings.Default);
        await GrantAsync(services, null, subjectId, PermissionConstant.Settings.ServiceConnections);
    }

    private static WebApplicationFactory<Program> WithSecondFactor(WebApplicationFactory<Program> factory, bool hasSecondFactor,
        List<(string Tenant, Guid UserId)>? queried = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IIdentitySecondFactorsApi>(new StubIdentitySecondFactorsApi((tenant, userId, _) =>
            {
                queried?.Add((tenant, userId));
                return Task.FromResult(StubIdentitySecondFactorsApi.Status(hasSecondFactor));
            }))));

    private static Task<HttpResponseMessage> ReplaceRolesAsync(HttpClient client, Guid userId) =>
        client.PutAsJsonAsync($"/api/v1/users/{userId}/roles", new { roleIds = Array.Empty<Guid>() });

    private static async Task GrantAsync(IServiceProvider services, Guid? tenantId, Guid userId, string permission)
    {
        await using var scope = services.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(tenantId))
        {
            await scope.ServiceProvider.GetRequiredService<IPermissionGrantManager>()
                .GrantAsync(permission, PermissionGrantProviderNames.User, userId.ToString());
        }
    }

    private static HttpClient Bearer(WebApplicationFactory<Program> host, string token)
    {
        var client = ProjectWebApplicationFactory.CreateProjectClient(host);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string Token(SecurityKey key, Guid subjectId, Guid? tenantId, string? acr) =>
        Token(key, subjectId.ToString(), tenantId, acr);

    private static string Token(SecurityKey key, string subject, Guid? tenantId, string? acr, Guid? homeUserId = null)
    {
        var claims = new Dictionary<string, object>
        {
            [CustomClaimTypes.Subject] = subject, ["jti"] = Guid.NewGuid().ToString(),
            ["auth_time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        if (acr is not null) claims["acr"] = acr;
        if (homeUserId is { } home) claims["home_sub"] = home.ToString();
        if (tenantId is { } tenant) claims[CustomClaimTypes.TenantId] = tenant.ToString();
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, Claims = claims, TokenType = "at+jwt",
            IssuedAt = DateTime.UtcNow, NotBefore = DateTime.UtcNow.AddSeconds(-5), Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
        });
    }
}
#endif
