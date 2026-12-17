#if (RemoteTokenAuth)
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Provider;
using CompanyName.ProjectName.Application.Shared;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.MultiTenancy.Context;
using Leistd.Security.Claims;
using Leistd.Security.Errors;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>资源服务的二次验证：在授权阶段按 Identity 签进令牌的声明判定（无因子豁免、开关、有效期），按调用方式回应。</summary>
public sealed class ResourceStepUpTests
{
    private const string Issuer = "https://identity.test/";
    private const string Audience = "resource-api";

    // 与 Identity 的默认策略一致：有第二因子、开启、5 分钟
    private static readonly (bool, bool, long) WithFactor = (true, true, 300);

    [Fact]
    public async Task A_browser_session_without_recent_multi_factor_gets_the_step_up_code_with_its_max_age()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(factory.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = SessionWithFactor(factory, subjectId, tenantId);
        session.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.StepUpMaxAgeHeader, "180");
        using (var me = await session.Client.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
        // 与 Bearer 挑战头的 max_age 同值，前端交给登录入口
        Assert.Equal(180, problem.GetProperty("maxAge").GetInt64());
    }

    [Fact]
    public async Task Missing_the_permission_is_a_plain_forbidden_without_a_step_up_challenge()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        using var session = SessionWithFactor(factory, subjectId, ProjectWebApplicationFactory.NewTenantId());

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(SecurityErrorCodes.StepUpRequired, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_without_a_second_factor_is_exempt()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(factory.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(factory, subjectId, tenantId);
        session.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.HasSecondFactorHeader, "false");
        using (var me = await session.Client.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        using var response = await ReplaceRolesAsync(session.Client, subjectId);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    // 令牌不带因子声明（其他签发方、升级前的旧令牌）：不豁免，照常挑战
    public async Task A_token_without_the_second_factor_claim_is_not_exempt()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(factory.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        using var session = ProjectWebApplicationFactory.CreateResourceSession(factory, subjectId, tenantId);
        session.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.HasSecondFactorHeader, "omit");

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
        await using var host = ProductionHost(production, key);
        var subjectId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, subjectId, PermissionConstant.Users.ManageRoles);
        // 有效期取令牌里签发时所属租户的策略：挑战按它给出 max_age
        var state = (true, true, 180L);

        using var singleFactor = Bearer(host, Token(key, subjectId.ToString(), tenantId, acr: null, stepUpState: state));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var challenged = await ReplaceRolesAsync(singleFactor, subjectId))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.Equal(
                "Bearer error=\"insufficient_user_authentication\", error_description=\"A different authentication level is required\", acr_values=\"mfa\", max_age=180",
                Assert.Single(challenged.Headers.WwwAuthenticate).ToString());
        }

        using var multiFactor = Bearer(host, Token(key, subjectId.ToString(), tenantId, acr: "mfa", stepUpState: state));
        using var allowed = await ReplaceRolesAsync(multiFactor, subjectId);
        Assert.True(allowed.IsSuccessStatusCode, await allowed.Content.ReadAsStringAsync());
    }

    [Fact]
    // 机器主体没有用户标识，也没有二次验证声明：不豁免，由其余授权要求按原规则拒绝
    public async Task A_machine_token_is_a_plain_forbidden()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = ProductionHost(production, key);
        var memberId = Guid.CreateVersion7();
        var tenantId = ProjectWebApplicationFactory.NewTenantId();
        await GrantAsync(host.Services, tenantId, memberId, PermissionConstant.Users.ManageRoles);

        using var machine = Bearer(host, Token(key, "client:orders-machine", tenantId, acr: null));
        using var forbidden = await ReplaceRolesAsync(machine, memberId);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.DoesNotContain(SecurityErrorCodes.StepUpRequired, await forbidden.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>敏感设置（服务连接）的写入要求近期多因素认证；日常设置的写入与读取不受影响，分组照常可管理（界面不会提前藏起设置）。</summary>
    [Fact]
    public async Task Writing_a_sensitive_setting_requires_step_up_while_everyday_writes_and_reads_do_not()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(factory.Services, subjectId);
        using var session = SessionWithFactor(factory, subjectId, tenantId: null);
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
        Assert.Equal(300, problem.GetProperty("maxAge").GetInt64());
    }

    /// <summary>没有该分组管理权时按原规则拒绝，不先发二次验证挑战（验证完了也写不进去）。</summary>
    [Fact]
    public async Task Writing_a_sensitive_setting_without_its_group_permission_is_a_plain_forbidden()
    {
        using var factory = new ProjectWebApplicationFactory();
        var subjectId = Guid.CreateVersion7();
        await GrantAsync(factory.Services, null, subjectId, PermissionConstant.Settings.Default);
        using var session = SessionWithFactor(factory, subjectId, tenantId: null);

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
        await using var host = ProductionHost(production, key);
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);

        using var singleFactor = Bearer(host, Token(key, subjectId.ToString(), tenantId: null, acr: null, stepUpState: WithFactor));
        using (var read = await singleFactor.GetAsync("/api/v1/settings"))
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using (var challenged = await WriteSettingAsync(singleFactor))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.Contains("error=\"insufficient_user_authentication\"", Assert.Single(challenged.Headers.WwwAuthenticate).ToString());
        }

        using var multiFactor = Bearer(host, Token(key, subjectId.ToString(), tenantId: null, acr: "mfa", stepUpState: WithFactor));
        using var allowed = await WriteSettingAsync(multiFactor);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
    }

    /// <summary>令牌签发时 Identity 已关闭开关：管理他人的操作与敏感设置写入（都是 <c>RequireFactor = false</c>）不再挑战。</summary>
    [Fact]
    public async Task A_token_issued_with_the_switch_off_lets_managing_others_and_settings_writes_through()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = ProductionHost(production, key);
        var subjectId = Guid.CreateVersion7();
        await GrantSettingsAsync(host.Services, subjectId);
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Users.ManageRoles);

        using var singleFactor = Bearer(host, Token(key, subjectId.ToString(), tenantId: null, acr: null, stepUpState: (true, false, 300)));
        using (var me = await singleFactor.GetAsync("/api/v1/auth/me"))
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using (var roles = await ReplaceRolesAsync(singleFactor, subjectId))
            Assert.True(roles.IsSuccessStatusCode, await roles.Content.ReadAsStringAsync());
        using (var settings = await WriteSettingAsync(singleFactor))
            Assert.Equal(HttpStatusCode.NoContent, settings.StatusCode);
    }

    /// <summary>令牌没有二次验证声明：取严，视为有因子、开启、5 分钟，多因素但已超过 5 分钟的会话同样挑战。</summary>
    [Fact]
    public async Task A_token_without_step_up_claims_means_a_factor_on_and_five_minutes()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "step-up-test" };
        using var production = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        await using var host = ProductionHost(production, key);
        var subjectId = Guid.CreateVersion7();
        await GrantAsync(host.Services, null, subjectId, PermissionConstant.Users.ManageRoles);

        foreach (var token in new[]
                 {
                     Token(key, subjectId.ToString(), tenantId: null, acr: null),
                     Token(key, subjectId.ToString(), tenantId: null, acr: "mfa", authenticatedAt: DateTimeOffset.UtcNow.AddMinutes(-6))
                 })
        {
            using var client = Bearer(host, token);
            using var challenged = await ReplaceRolesAsync(client, subjectId);
            Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
            Assert.EndsWith("max_age=300", Assert.Single(challenged.Headers.WwwAuthenticate).ToString(), StringComparison.Ordinal);
        }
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

    // 浏览器会话（测试主体）带上本人有第二因子的声明
    private static AuthenticatedSession SessionWithFactor(WebApplicationFactory<Program> host, Guid subjectId, Guid? tenantId)
    {
        var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId);
        session.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.HasSecondFactorHeader, "true");
        return session;
    }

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

    /// <param name="key">签名密钥。</param>
    /// <param name="subject">主体标识。</param>
    /// <param name="tenantId">租户声明。</param>
    /// <param name="acr">认证上下文；null 表示单因素。</param>
    /// <param name="authenticatedAt">认证时刻，默认此刻。</param>
    /// <param name="stepUpState">Identity 签进令牌的二次验证状态；null 表示不带这三项声明。</param>
    private static string Token(
        SecurityKey key, string subject, Guid? tenantId, string? acr, DateTimeOffset? authenticatedAt = null,
        (bool HasSecondFactor, bool Enabled, long MaxAgeSeconds)? stepUpState = default)
    {
        var claims = new Dictionary<string, object>
        {
            [CustomClaimTypes.Subject] = subject, ["jti"] = Guid.NewGuid().ToString(),
            ["auth_time"] = (authenticatedAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds()
        };
        if (acr is not null) claims["acr"] = acr;
        if (stepUpState is { } state)
        {
            claims[StepUpStateClaimTypes.HasSecondFactor] = state.HasSecondFactor;
            claims[StepUpStateClaimTypes.Enabled] = state.Enabled;
            claims[StepUpStateClaimTypes.MaxAge] = state.MaxAgeSeconds;
        }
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
