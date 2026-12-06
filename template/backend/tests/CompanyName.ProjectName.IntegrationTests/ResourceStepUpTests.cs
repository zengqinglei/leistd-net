#if (RemoteTokenAuth)
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Provider;
using CompanyName.ProjectName.Infrastructure.Settings;
using CompanyName.ProjectName.Infrastructure.Users;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.MultiTenancy.Context;
using Leistd.Security.Claims;
using Leistd.Security.Errors;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>资源服务的二次验证：在授权阶段判定，开关与有效期取 Identity 的共享设置（按当前租户），按调用方式回应。</summary>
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
        // 有效期取请求所在租户在 Identity 的设置：挑战按它给出 max_age
        host.Services.GetRequiredService<IdentitySharedSettingsStub>()
            .Set(tenantId, IdentitySharedSettings.RecentVerificationWindowMinutes, "3");

        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId, acr: null));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var challenged = await ReplaceRolesAsync(singleFactor, subjectId))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.Equal(
                "Bearer error=\"insufficient_user_authentication\", error_description=\"A different authentication level is required\", acr_values=\"mfa\", max_age=180",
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

    /// <summary>敏感设置（服务连接）的写入要求近期多因素认证；日常设置的写入与读取不受影响，分组照常可管理（界面不会提前藏起设置）。</summary>
    [Fact]
    public async Task Writing_a_sensitive_setting_requires_step_up_while_everyday_writes_and_reads_do_not()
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

        using (var everyday = await session.Client.PutAsJsonAsync("/api/v1/settings/current-tenant",
                   new { name = SettingConstant.Logging.RequestLogging, value = "false" }))
            Assert.Equal(HttpStatusCode.NoContent, everyday.StatusCode);

        using var response = await WriteSettingAsync(session.Client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
    }

    /// <summary>没有该分组管理权时按原规则拒绝，不先发二次验证挑战（验证完了也写不进去）。</summary>
    [Fact]
    public async Task Writing_a_sensitive_setting_without_its_group_permission_is_a_plain_forbidden()
    {
        using var factory = new ProjectWebApplicationFactory();
        await using var host = WithSecondFactor(factory, true);
        var subjectId = Guid.CreateVersion7();
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Settings.Default);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId: null);

        using var response = await WriteSettingAsync(session.Client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(SecurityErrorCodes.StepUpRequired, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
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

    /// <summary>Identity 关闭开关后，管理他人的操作与敏感设置写入（都是 <c>RequireFactor = false</c>）不再挑战。</summary>
    [Fact]
    public async Task Turning_the_switch_off_in_Identity_lets_managing_others_and_settings_writes_through()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = ProductionHost(WithSecondFactor(production, true), key);
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Users.ManageRoles);
        host.Services.GetRequiredService<IdentitySharedSettingsStub>()
            .Set(null, IdentitySharedSettings.RecentVerificationEnabled, "false");

        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: null));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var roles = await ReplaceRolesAsync(singleFactor, subjectId))
            Assert.True(roles.IsSuccessStatusCode, await roles.Content.ReadAsStringAsync());
        using (var settings = await WriteSettingAsync(singleFactor))
            Assert.Equal(HttpStatusCode.NoContent, settings.StatusCode);
    }

    /// <summary>新鲜期过后 Identity 暂不可达：沿用缓存里的旧值（开关关闭），照常放行。</summary>
    [Fact]
    public async Task A_stale_cached_policy_keeps_applying_while_Identity_is_unreachable()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        // 缓存条目在 MaxStaleness（默认 1 小时）内不会被本地缓存按真实时间逐出，新鲜期由注入的时钟判定
        await using var host = ProductionHost(WithSecondFactor(production, true), key)
            .WithWebHostBuilder(builder => builder
                .UseSetting("Leistd:ServiceClients:Identity:FreshFor", "00:01:00")
                .ConfigureTestServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                }));
        var subjectId = Guid.CreateVersion7();
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Users.ManageRoles);
        var identity = host.Services.GetRequiredService<IdentitySharedSettingsStub>();
        identity.Set(null, IdentitySharedSettings.RecentVerificationEnabled, "false");
        using var singleFactor = Bearer(host, Token(key, subjectId, tenantId: null, acr: null));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var first = await ReplaceRolesAsync(singleFactor, subjectId))
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        identity.Unavailable = true;
        var before = identity.Requests.Count;

        using var stale = await ReplaceRolesAsync(singleFactor, subjectId);
        Assert.True(stale.IsSuccessStatusCode, await stale.Content.ReadAsStringAsync());
        // 确实回源过、并且失败了：放行靠的是旧值
        Assert.True(identity.Requests.Count > before);
    }

    /// <summary>没有可用缓存且 Identity 不可达：按兜底值（开启、5 分钟）判定，多因素但已超过 5 分钟的会话同样挑战。</summary>
    [Fact]
    public async Task Without_a_usable_cache_an_unreachable_Identity_means_on_and_five_minutes()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = ProductionHost(WithSecondFactor(production, true), key);
        var subjectId = Guid.CreateVersion7();
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Users.ManageRoles);
        var identity = host.Services.GetRequiredService<IdentitySharedSettingsStub>();
        // 关掉的开关读不到：兜底不会比它更松
        identity.Set(null, IdentitySharedSettings.RecentVerificationEnabled, "false");
        identity.Unavailable = true;

        foreach (var token in new[]
                 {
                     Token(key, subjectId, tenantId: null, acr: null),
                     Token(key, subjectId.ToString(), tenantId: null, acr: "mfa", authenticatedAt: DateTimeOffset.UtcNow.AddMinutes(-6))
                 })
        {
            using var client = Bearer(host, token);
            using var challenged = await ReplaceRolesAsync(client, subjectId);
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.EndsWith("max_age=300", Assert.Single(challenged.Headers.WwwAuthenticate).ToString(), StringComparison.Ordinal);
        }
        Assert.NotEmpty(identity.Requests);
    }

    private static WebApplicationFactory<Program> ProductionHost(WebApplicationFactory<Program> factory, SecurityKey key) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Audience", Audience)
            .ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                options.Configuration.SigningKeys.Add(key);
            })));

    private static Task<HttpResponseMessage> WriteSettingAsync(HttpClient client) =>
        client.PutAsJsonAsync("/api/v1/settings/current-tenant",
            new { name = SettingConstant.ServiceConnections.ClientId, value = "rotated-worker" });

    // 宿主主体：系统设置入口、服务连接与运维分组（侧别 Host）
    private static async Task GrantSettingsAsync(IServiceProvider services, Guid subjectId)
    {
        await GrantAsync(services, null, subjectId, PermissionConstant.Settings.Default);
        await GrantAsync(services, null, subjectId, PermissionConstant.Settings.ServiceConnections);
        await GrantAsync(services, null, subjectId, PermissionConstant.Settings.Operations);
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

    private static string Token(
        SecurityKey key, string subject, Guid? tenantId, string? acr, Guid? homeUserId = null, DateTimeOffset? authenticatedAt = null)
    {
        var claims = new Dictionary<string, object>
        {
            [CustomClaimTypes.Subject] = subject, ["jti"] = Guid.NewGuid().ToString(),
            ["auth_time"] = (authenticatedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds()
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
