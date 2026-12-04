#if (RemoteTokenAuth)
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Application.Settings.Errors;
using CompanyName.ProjectName.Application.Settings.Provider;
using CompanyName.ProjectName.Infrastructure.Users;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.Security.Errors;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Client.SystemNetHttp;

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>服务连接设置：分组与只写的密钥、写入入口的地址校验，以及保存后不重启即用于下一次机器调用。</summary>
/// <remarks>机器调用经真实的服务客户端管道与官方 OpenIddict 客户端；Identity 是进程内的替身，记下令牌请求与业务请求。</remarks>
public sealed class ResourceServiceConnectionTests : IDisposable
{
    private const string ClientId = SettingConstant.ServiceConnections.ClientId;
    private const string ClientSecret = SettingConstant.ServiceConnections.ClientSecret;
    private const string IdentityBaseAddress = SettingConstant.ServiceConnections.IdentityBaseAddress;

    private readonly ProjectWebApplicationFactory factory = new();

    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task The_group_holds_three_host_settings_and_the_secret_is_write_only()
    {
        using var session = await ManagerSessionAsync(factory);

        var group = await GroupAsync(session.Client);
        Assert.Equal([ClientId, ClientSecret, IdentityBaseAddress], group.Select(setting => setting.GetProperty("name").GetString()));
        Assert.All(group, setting =>
        {
            Assert.True(setting.GetProperty("allowsHostScope").GetBoolean());
            Assert.True(setting.GetProperty("canManage").GetBoolean());
        });
        // 非机密项的默认值是部署基线；密钥没有默认值，库里也还没有覆盖
        Assert.Equal("resource-test-worker", Find(group, ClientId).GetProperty("defaultValue").GetString());
        Assert.Equal("https://identity.test/", Find(group, IdentityBaseAddress).GetProperty("defaultValue").GetString());
        Assert.True(Find(group, ClientSecret).GetProperty("isSecret").GetBoolean());
        Assert.False(Find(group, ClientSecret).GetProperty("hasSecretValue").GetBoolean());

        using (var write = await WriteAsync(session.Client, ClientSecret, "rotated-secret"))
            Assert.Equal(HttpStatusCode.NoContent, write.StatusCode);

        using var read = await session.Client.GetAsync("/api/v1/settings");
        var body = await read.Content.ReadAsStringAsync();
        var secret = Find(Group(body), ClientSecret);
        Assert.True(secret.GetProperty("hasSecretValue").GetBoolean());
        Assert.False(HasValue(secret, "tenantValue"));
        Assert.DoesNotContain("rotated-secret", body, StringComparison.Ordinal);
    }

    /// <summary>地址值域同遥测导出地址：拒绝时不落库，被拒的值（可能夹带凭据）不出现在错误里。</summary>
    [Theory]
    [InlineData("identity.test")]
    [InlineData("ftp://identity.test/")]
    [InlineData("https://identity.test/internal?key=secret")]
    [InlineData("https://identity.test/internal#secret")]
    [InlineData("https://user:secret@identity.test/")]
    public async Task A_malformed_identity_address_is_rejected_at_write(string value)
    {
        using var session = await ManagerSessionAsync(factory);

        using var response = await WriteAsync(session.Client, IdentityBaseAddress, value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(AppSettingErrorCodes.ServiceConnectionAddressInvalid, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("secret", body, StringComparison.Ordinal);
        Assert.False(HasValue(Find(await GroupAsync(session.Client), IdentityBaseAddress), "tenantValue"));
    }

    [Fact]
    public async Task Saved_credentials_and_address_reach_the_next_machine_call_without_restart()
    {
        var identity = new FakeIdentity();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new RouteToFakeIdentity(identity))));
        var clients = host.Services.GetRequiredService<IHttpClientFactory>();
        using var admin = await ManagerSessionAsync(host, multiFactor: true);

        // 部署配置：库里没有覆盖时用部署的凭据与地址
        await CallAsync(clients);
        Assert.Equal(("resource-test-worker", "resource-test-worker-secret"), Assert.Single(identity.TokenRequests));
        Assert.Equal("https://identity.test/api/v1/probe", identity.LastCall.Uri);

        // 换 ClientId：缓存键随之变化，下一次机器调用即取新令牌
        await SaveAsync(admin.Client, ClientId, "rotated-worker");
        await CallAsync(clients);
        Assert.Equal(("rotated-worker", "resource-test-worker-secret"), identity.TokenRequests[^1]);
        var cachedToken = identity.LastCall.Token;

        // 只换密钥：已缓存的令牌用到过期（框架既定行为）；令牌被拒清掉缓存后，下一次实际取令牌用新密钥
        await SaveAsync(admin.Client, ClientSecret, "rotated-secret");
        identity.RejectNextCall = true;
        await CallAsync(clients, HttpStatusCode.Unauthorized);
        Assert.Equal(2, identity.TokenRequests.Count);
        Assert.Equal(cachedToken, identity.LastCall.Token);
        await CallAsync(clients);
        Assert.Equal(("rotated-worker", "rotated-secret"), identity.TokenRequests[^1]);

        // 换地址：之后新建的客户端用新地址；令牌仍向部署的签发者取
        await SaveAsync(admin.Client, IdentityBaseAddress, "https://identity-internal.test/base/");
        await CallAsync(clients);
        Assert.Equal("https://identity-internal.test/base/api/v1/probe", identity.LastCall.Uri);

        // 清除即回到部署配置
        await SaveAsync(admin.Client, IdentityBaseAddress, null);
        await CallAsync(clients);
        Assert.Equal("https://identity.test/api/v1/probe", identity.LastCall.Uri);
    }

    /// <summary>
    /// 先存了新 ClientId、还没存配套密钥时，没有第二因子的管理员再写设置：因子查询用错配的凭据取不到令牌，
    /// 不答 5xx，而是照常要求二次验证；完成验证后能存进纠正值，之后的写入恢复豁免。
    /// </summary>
    [Fact]
    public async Task Broken_machine_credentials_still_leave_a_step_up_path_to_fix_them()
    {
        var identity = new FakeIdentity
        {
            AcceptedCredentials = [("resource-test-worker", "resource-test-worker-secret"), ("rotated-worker", "rotated-secret")]
        };
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // 用真实的因子查询客户端（经服务连接取机器令牌），不用工厂的替身
            services.Remove(services.Single(descriptor => descriptor.ImplementationInstance is StubIdentitySecondFactorsApi));
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new RouteToFakeIdentity(identity));
        }));
        using var admin = await ManagerSessionAsync(host, multiFactor: false);
        // 因子查询可用时，没有第二因子的管理员豁免
        using (var exempt = await WriteAsync(admin.Client, ClientId, "rotated-worker"))
            Assert.Equal(HttpStatusCode.NoContent, exempt.StatusCode);

        using (var challenged = await WriteAsync(admin.Client, ClientSecret, "rotated-secret"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, challenged.StatusCode);
            var problem = await challenged.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
        }
        Assert.Contains(("rotated-worker", "resource-test-worker-secret"), identity.TokenRequests);

        // 小窗完成多因素认证后重发，纠正值存得进去；凭据配套后查询恢复，豁免照旧
        admin.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.MultiFactorHeader, "true");
        await SaveAsync(admin.Client, ClientSecret, "rotated-secret");
        admin.Client.DefaultRequestHeaders.Remove(ResourceTestAuthenticationHandler.MultiFactorHeader);
        await SaveAsync(admin.Client, IdentityBaseAddress, "https://identity.test/");
    }

    // 系统目录的命名客户端：以机器身份调用 Identity，地址取 Leistd:ServiceClients:Identity
    private static async Task CallAsync(IHttpClientFactory clients, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var client = clients.CreateClient("IdentitySystems");
        using var response = await client.GetAsync("api/v1/probe");
        Assert.Equal(expected, response.StatusCode);
    }

    // 经实际写入端点保存（授权含二次验证）：提交后本进程立即应用到配置源
    private static async Task SaveAsync(HttpClient client, string name, string? value)
    {
        using var response = await WriteAsync(client, name, value);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // 持有系统设置入口与服务连接分组权限的宿主主体；先读一次 /auth/me，让本服务登记这名成员
    // multiFactor 为真时视为刚完成多因素认证，写入不经因子查询
    private static async Task<AuthenticatedSession> ManagerSessionAsync(WebApplicationFactory<Program> host, bool multiFactor = false)
    {
        var subjectId = Guid.CreateVersion7();
        var session = ProjectWebApplicationFactory.CreateResourceSession(host, subjectId, tenantId: null);
        if (multiFactor)
            session.Client.DefaultRequestHeaders.Add(ResourceTestAuthenticationHandler.MultiFactorHeader, "true");
        (await session.Client.GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        await using var scope = host.Services.CreateAsyncScope();
        var grants = scope.ServiceProvider.GetRequiredService<IPermissionGrantManager>();
        await grants.GrantAsync(PermissionConstant.Settings.Default, PermissionGrantProviderNames.User, subjectId.ToString());
        await grants.GrantAsync(PermissionConstant.Settings.ServiceConnections, PermissionGrantProviderNames.User, subjectId.ToString());
        return session;
    }

    private static Task<HttpResponseMessage> WriteAsync(HttpClient client, string name, string? value)
        => client.PutAsJsonAsync("/api/v1/settings/current-tenant", new { name, value });

    private static async Task<List<JsonElement>> GroupAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/settings");
        response.EnsureSuccessStatusCode();
        return Group(await response.Content.ReadAsStringAsync());
    }

    private static List<JsonElement> Group(string body)
        => JsonDocument.Parse(body).RootElement.EnumerateArray()
            .Where(setting => setting.GetProperty("group").GetString() == SettingConstant.Groups.ServiceConnections)
            .ToList();

    // 响应省略值为 null 的属性
    private static bool HasValue(JsonElement setting, string property)
        => setting.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null;

    private static JsonElement Find(IEnumerable<JsonElement> group, string name)
        => group.Single(setting => setting.GetProperty("name").GetString() == name);

    /// <summary>把官方 OpenIddict 客户端、系统目录与因子查询客户端的出站请求交给 Identity 替身，其余客户端不动。</summary>
    private sealed class RouteToFakeIdentity(FakeIdentity identity) : IHttpMessageHandlerBuilderFilter
    {
        private static readonly string OpenIddictClients = typeof(OpenIddictClientSystemNetHttpOptions).Assembly.GetName().Name!;

        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            if (builder.Name is "IdentitySystems" or "IdentitySecondFactors" || builder.Name?.StartsWith(OpenIddictClients, StringComparison.Ordinal) == true)
                builder.PrimaryHandler = identity;
        };
    }

    /// <summary>Identity 替身：发现文档、签名密钥、令牌端点（client_secret_post）与因子查询（一律无因子），其余请求当作业务调用记下。</summary>
    private sealed class FakeIdentity : HttpMessageHandler
    {
        private const string Issuer = "https://identity.test/";
        private readonly object jwks;
        private int issued;

        public FakeIdentity()
        {
            using var rsa = RSA.Create(2048);
            var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa.ExportParameters(false)));
            jwks = new { keys = new[] { new { kty = "RSA", e = jwk.E, n = jwk.N, use = "sig", kid = "test" } } };
        }

        public List<(string ClientId, string Secret)> TokenRequests { get; } = [];

        public (string Uri, string? Token) LastCall { get; private set; }

        public bool RejectNextCall { get; set; }

        /// <summary>令牌端点接受的凭据；为空时一律接受。</summary>
        public IReadOnlyCollection<(string ClientId, string Secret)>? AcceptedCredentials { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsoluteUri == $"{Issuer}.well-known/openid-configuration")
                return Json(new
                {
                    issuer = Issuer, token_endpoint = $"{Issuer}connect/token", jwks_uri = $"{Issuer}jwks",
                    response_types_supported = new[] { "code" }, subject_types_supported = new[] { "public" },
                    id_token_signing_alg_values_supported = new[] { "RS256" },
                    token_endpoint_auth_methods_supported = new[] { "client_secret_post" },
                    grant_types_supported = new[] { "client_credentials" }
                });
            if (uri.AbsoluteUri == $"{Issuer}jwks")
                return Json(jwks);
            if (uri.AbsoluteUri == $"{Issuer}connect/token")
            {
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                var credentials = (form["client_id"].ToString(), form["client_secret"].ToString());
                lock (TokenRequests) TokenRequests.Add(credentials);
                if (AcceptedCredentials?.Contains(credentials) == false)
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_client" }) };
                return Json(new { access_token = $"machine-{Interlocked.Increment(ref issued)}", token_type = "Bearer", expires_in = 600 });
            }

            if (uri.AbsolutePath.EndsWith("/second-factor", StringComparison.Ordinal))
                return Json(new { hasSecondFactor = false });

            LastCall = (uri.AbsoluteUri, request.Headers.Authorization?.Parameter);
            var status = RejectNextCall ? HttpStatusCode.Unauthorized : HttpStatusCode.OK;
            RejectNextCall = false;
            return new HttpResponseMessage(status) { Content = new StringContent("[]", Encoding.UTF8, "application/json") };
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
#endif
