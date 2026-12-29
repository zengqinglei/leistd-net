#if (RemoteTokenAuth)
using Leistd.Security.AspNetCore.Cookies;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
#if (!IncludeMultiTenancy)
using CompanyName.ProjectName.Infrastructure.Persistence;
using Leistd.Security.Claims;
using Microsoft.EntityFrameworkCore;
#endif
using CompanyName.ProjectName.Application.Shared;
using CompanyName.ProjectName.Api.Auth.Sessions;
using Leistd.ServiceClient.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using Leistd.Lock.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using System.Text.RegularExpressions;

#if (TenantWorkspace)
using CompanyName.ProjectName.Application.Permissions.Provider;
using CompanyName.ProjectName.Infrastructure.Users;
using Leistd.Authorization.Constants;
using Leistd.Authorization.Grants;
using Leistd.MultiTenancy.Context;
using Leistd.Security.Errors;
using Leistd.ExceptionHandling;
using Leistd.MultiTenancy.Stores;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.Client;
using OpenIddict.Client.SystemNetHttp;
#endif

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>真实官方 OIDC/Cookie 处理器，只替换签发方的 HTTP 后端。</summary>
public sealed class ResourceBrowserSessionTests
{
    private const string SignedOutCookieName = "__Host-Http-CompanyName.ProjectName.SignedOut";

#if (TenantWorkspace)
    [Theory]
    [InlineData(120)]
    [InlineData(600)]
    public async Task Workspace_cache_expires_at_the_token_expiry_or_four_minutes_and_isolates_tickets(int lifetime)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var issuer = new Issuer { WorkspaceLifetime = lifetime, WorkspaceClock = clock };
        using var host = WorkspaceHost(factory, issuer, clock);
        var cookie = await LoginAsync(host, issuer);
        async Task<string?> TokenAsync(string session, string workspace = "acme")
        {
            using var browser = Client(host, session);
            browser.DefaultRequestHeaders.Add("X-Workspace", workspace);
            using var response = await browser.GetAsync(AccessTokenProbe.Path);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadAsStringAsync();
        }
        var first = await TokenAsync(cookie);
        Assert.Equal(first, await TokenAsync(cookie));
        Assert.Equal(1, issuer.WorkspaceExchanges);
        var otherCookie = await LoginAsync(host, issuer);
        Assert.NotEqual(first, await TokenAsync(otherCookie));
        Assert.Equal(2, issuer.WorkspaceExchanges);
        clock.Advance(TimeSpan.FromSeconds(Math.Min(lifetime, 240) + 1));
        Assert.NotEqual(first, await TokenAsync(cookie));
        Assert.Equal(3, issuer.WorkspaceExchanges);
        using var homeBrowser = Client(host, cookie);
        homeBrowser.DefaultRequestHeaders.Add("X-Workspace", "unavailable");
        using var list = await homeBrowser.GetAsync("/api/v1/auth/me/workspaces");
        Assert.True(list.IsSuccessStatusCode, await list.Content.ReadAsStringAsync());
        using var document = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(issuer.WorkspaceMemberId, Assert.Single(document.RootElement.EnumerateArray()).GetProperty("userId").GetString());
        Assert.Equal(3, issuer.WorkspaceExchanges);
        using var rejected = await homeBrowser.GetAsync("/api/v1/users");
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        using var me = await homeBrowser.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    // 本人凭据不再被接受（会话结束、账号停用）答 401 与固定码，前端整页重新登录；没有这个工作区仍是 403
    [Theory]
    [InlineData("invalid_grant", HttpStatusCode.Unauthorized)]
    [InlineData("invalid_target", HttpStatusCode.Forbidden)]
    public async Task A_rejected_workspace_exchange_requires_authentication_only_when_the_user_grant_is_invalid(string error, HttpStatusCode expected)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer { WorkspaceExchangeError = error };
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System);
        var cookie = await LoginAsync(host, issuer);
        using var browser = Client(host, cookie);
        browser.DefaultRequestHeaders.Add("X-Workspace", "acme");

        // 走业务端点：认证在全局异常处理之内执行，与真实请求同一路径
        using var response = await browser.GetAsync("/api/v1/users?offset=0&limit=10");

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(1, issuer.WorkspaceExchanges);
        if (expected == HttpStatusCode.Unauthorized)
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(AuthenticationRequiredException.ErrorCode, problem.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task The_workspace_linked_account_is_bootstrapped_from_its_own_administrator_status()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        var queried = new List<(string Tenant, Guid Subject)>();
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IIdentityAdministratorsApi>(new StubIdentityAdministratorsApi((tenant, id, _) =>
                {
                    queried.Add((tenant, id));
                    return Task.FromResult(StubIdentityAdministratorsApi.Status(tenant == issuer.WorkspaceTenantId.ToString()
                        && id.ToString() == issuer.WorkspaceMemberId));
                }))));
        var cookie = await LoginAsync(host, issuer);
        using var browser = Client(host, cookie);
        browser.DefaultRequestHeaders.Add("X-Workspace", "acme");

        using var response = await browser.GetAsync("/api/v1/users?offset=0&limit=10");

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Contains((issuer.WorkspaceTenantId.ToString(), Guid.Parse(issuer.WorkspaceMemberId)), queried);
    }

    [Fact]
    public async Task Oidc_login_as_another_user_does_not_reuse_the_previous_workspace_subject()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System);
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true
        });
        async Task SignInAsync()
        {
            using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");
            var query = AuthorizationRequest(challenge);
            issuer.Nonce = query["nonce"];
            using var callback = await browser.GetAsync(SignInCallback(query["state"]));
            Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
            ProjectWebApplicationFactory.AssertSessionCookieContract(callback);
        }
        async Task<JsonWebToken> WorkspaceTokenAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AccessTokenProbe.Path);
            request.Headers.Add("X-Workspace", "acme");
            using var response = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return new JsonWebToken(await response.Content.ReadAsStringAsync());
        }
        await SignInAsync();
        var oldSubject = issuer.Subject;
        var oldMember = issuer.WorkspaceMemberId;
        var first = await WorkspaceTokenAsync();
        Assert.Equal(oldMember, first.Subject);
        Assert.Equal(oldSubject, first.GetClaim("home_sub").Value);
        issuer.Subject = Guid.NewGuid().ToString();
        issuer.Username = "oidc-user-b";
        issuer.Email = "user-b@example.test";
        issuer.WorkspaceMemberId = Guid.NewGuid().ToString();

        await SignInAsync();
        var second = await WorkspaceTokenAsync();

        Assert.Equal(issuer.WorkspaceMemberId, second.Subject);
        Assert.Equal(issuer.Subject, second.GetClaim("home_sub").Value);
        Assert.NotEqual(oldMember, second.Subject);
        Assert.Equal(2, issuer.WorkspaceExchanges);
        using var me = JsonDocument.Parse(await browser.GetStringAsync("/api/v1/auth/me"));
        Assert.Equal(issuer.Subject, me.RootElement.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("subject", null)]
    [InlineData("subject", "")]
    [InlineData("ticket", null)]
    [InlineData("ticket", "")]
    public async Task Workspace_tokens_are_not_cached_without_a_subject_or_ticket_key(string missing, string? value)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.Configure<CookieAuthenticationOptions>(
                AuthenticationSchemeNames.SessionCookie, options =>
                {
                    var validate = options.Events.OnValidatePrincipal;
                    options.Events.OnValidatePrincipal = async context =>
                    {
                        await validate(context);
                        if (missing == "ticket")
                            context.Properties.Items[DistributedTicketStore.TicketKeyProperty] = value;
                        else
                        {
                            var identity = (ClaimsIdentity)context.Principal!.Identity!;
                            foreach (var claim in identity.FindAll("sub").ToArray()) identity.RemoveClaim(claim);
                            if (value is not null) identity.AddClaim(new Claim("sub", value));
                        }
                    };
                })));
        var cookie = await LoginAsync(host, issuer);
        using var browser = Client(host, cookie);
        browser.DefaultRequestHeaders.Add("X-Workspace", "acme");

        using var first = await browser.GetAsync(AccessTokenProbe.Path);
        using var second = await browser.GetAsync(AccessTokenProbe.Path);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, issuer.WorkspaceExchanges);
        Assert.NotEqual(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
    }

    private static WebApplicationFactory<Program> WorkspaceHost(ProjectWebApplicationFactory factory, Issuer issuer, TimeProvider clock) =>
        Host(factory, issuer).WithWebHostBuilder(builder => builder
            .UseSetting("Authentication:Issuer", Issuer.Address)
            .UseSetting("Leistd:ServiceAuth:Authority", Issuer.Address)
            .UseSetting("Leistd:ServiceAuth:ClientId", "resource-owner")
            .UseSetting("Leistd:ServiceAuth:ClientSecret", "ResourceOwner!Secret1")
            .UseSetting("Leistd:ServiceClients:Identity:BaseAddress", Issuer.Address)
            .UseSetting("Leistd:ServiceClients:Identity:Scope", "identity-api")
            .UseSetting("Leistd:ServiceClients:Identity:TokenExchange:Audience", "identity-api")
            .UseSetting("Leistd:ServiceClients:Identity:TokenExchange:Scope", "identity-api")
            .ConfigureTestServices(services =>
            {
                services.AddSingleton(clock);
                services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new WorkspaceTransport(issuer));
                services.Configure<OpenIddictClientOptions>(options =>
                {
                    foreach (var registration in options.Registrations)
                    {
                        registration.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer.Address), TokenEndpoint = new Uri(Issuer.Address + "token") };
                        registration.Configuration.GrantTypesSupported.Add("urn:ietf:params:oauth:grant-type:token-exchange");
                        registration.Configuration.GrantTypesSupported.Add("client_credentials");
                        registration.Configuration.TokenEndpointAuthMethodsSupported.Add("client_secret_post");
                    }
                });
            }));

    private sealed class WorkspaceTransport(HttpMessageHandler issuer) : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            if (builder.Name!.StartsWith(typeof(OpenIddictClientSystemNetHttpOptions).Assembly.GetName().Name!, StringComparison.Ordinal) ||
                builder.Name is "IdentityWorkspaces" or "WorkspaceTenants")
                builder.PrimaryHandler = issuer;
        };
    }
#endif

#if (!IncludeMultiTenancy)
    [Theory]
    [InlineData("tenant")]
    [InlineData("malformed")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("conflicting")]
    public async Task A_cached_cookie_with_an_invalid_scope_is_rejected_before_projection(string kind)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var reference = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!;
        var key = reference.Principal.Claims.Single().Value;
        var original = (await options.SessionStore!.RetrieveAsync(key))!;
        var tenant = Guid.NewGuid().ToString();
        var tenants = kind switch
        {
            "tenant" => new[] { tenant },
            "malformed" => new[] { "not-a-guid" },
            "empty" => new[] { "" },
            "duplicate" => new[] { tenant, tenant },
            "conflicting" => new[] { tenant, Guid.NewGuid().ToString() },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var claims = original.Principal.Claims.Concat(tenants.Select(value => new Claim(CustomClaimTypes.TenantId, value)));
        var changed = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationSchemeNames.SessionCookie)),
            original.Properties, original.AuthenticationScheme);
        await options.SessionStore.RenewAsync(key, changed);
        using var browser = Client(host, cookie);
        using var rejected = await browser.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MyProjectDbContext>();
        var subject = Guid.Parse(issuer.Subject);
        Assert.False(await db.Users.IgnoreQueryFilters().AnyAsync(user => user.Id == subject));
        await options.SessionStore.RenewAsync(key, original);
        using var accepted = await browser.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.True(await db.Users.IgnoreQueryFilters().AnyAsync(user => user.Id == subject));
    }
#endif

    [Fact]
    public async Task Official_code_flow_keeps_tokens_on_the_server_and_rejects_a_deleted_ticket()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var reference = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!;
        Assert.Null(reference.Properties.GetTokenValue("access_token"));
        Assert.Null(reference.Properties.GetTokenValue("refresh_token"));
        Assert.Null(reference.Properties.GetTokenValue("id_token"));
        Assert.Single(reference.Principal.Claims);
        var key = reference.Principal.Claims.Single().Value;
        var ticket = await options.SessionStore!.RetrieveAsync(key);
        Assert.NotNull(ticket);
        Assert.NotNull(ticket.Properties.GetTokenValue("access_token"));
        Assert.Equal("refresh-1", ticket.Properties.GetTokenValue("refresh_token"));
        Assert.NotNull(ticket.Properties.GetTokenValue("id_token"));
        using var browser = Client(host, cookie);
        var me = await browser.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal(issuer.Subject, me.GetProperty("id").GetString());
        Assert.Equal("oidc-user", me.GetProperty("username").GetString());
        // 签发方的 operator 声明不属于本资源服务的授权事实。
        Assert.Empty(me.GetProperty("roles").EnumerateArray());
        Assert.False(me.GetProperty("isSuperAdmin").GetBoolean());
        Assert.False(me.TryGetProperty("isActive", out _));
        Assert.False(me.TryGetProperty("creationTime", out _));
        browser.DefaultRequestHeaders.Authorization = new("Bearer", "invalid-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        browser.DefaultRequestHeaders.Authorization = null;
        await options.SessionStore.RemoveAsync(key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    /// <summary>会话主体只由访问令牌构建，登录与续期同源：访问令牌里的 acr、aud 等登录时就在，首次续期前后声明一致，不混入 id_token。</summary>
    /// <remarks>
    /// 官方处理器在 OnTokenValidated 之后还会对换上的主体执行默认 ClaimActions，删掉 acr、aud、iss、exp 等；
    /// 续期不经过它，这些声明首次续期后才出现。派生项目按访问令牌声明做判断（如近期认证）时，结果随会话是否续期过而变。
    /// </remarks>
    [Fact]
    public async Task The_session_principal_keeps_access_token_claims_from_login_through_refresh()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;

        var login = (await options.SessionStore!.RetrieveAsync(key))!.Principal;
        AssertBuiltFromAccessToken(login);
        var loginTypes = login.Claims.Select(claim => claim.Type).Distinct().Order().ToArray();

        var ticket = (await options.SessionStore.RetrieveAsync(key))!;
        ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
        await options.SessionStore.RenewAsync(key, ticket);
        using var browser = Client(host, cookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(1, issuer.RefreshCount);

        var refreshed = (await options.SessionStore.RetrieveAsync(key))!.Principal;
        AssertBuiltFromAccessToken(refreshed);
        // 签发方夹具每次签同样结构的令牌：声明类型应一致（jti、时间等取值可以变）
        Assert.Equal(loginTypes, refreshed.Claims.Select(claim => claim.Type).Distinct().Order().ToArray());

        static void AssertBuiltFromAccessToken(ClaimsPrincipal principal)
        {
            Assert.True(principal.Identity?.IsAuthenticated);
            Assert.Equal(Issuer.AccessTokenAcr, Assert.Single(principal.FindAll("acr")).Value);
            Assert.Contains(principal.FindAll("aud"), claim => claim.Value == "resource-api");
            Assert.Null(principal.FindFirst("id_token_only"));
        }
    }

    /// <summary>
    /// 服务间调用只拿到经过认证的访问令牌：会话取服务端票据里的，合法 Bearer 取验证后的；
    /// Bearer 被拒时，OpenIddict 的失败结果里仍带着原令牌，也不能交出去。
    /// </summary>
    [Fact]
    public async Task User_access_token_comes_only_from_a_successful_authentication()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var stored = (await options.SessionStore!.RetrieveAsync(key))!.Properties.GetTokenValue("access_token");
        Assert.NotNull(stored);

        Assert.Equal(stored, await AccessTokenAsync(host, "Cookie", cookie));
        Assert.Equal(stored, await AccessTokenAsync(host, "Authorization", "Bearer " + stored));
        Assert.Null(await AccessTokenAsync(host, "Authorization", "Bearer rejected-token"));
    }

    [Fact]
    public async Task Concurrent_requests_refresh_once_and_use_the_rotated_refresh_token()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        async Task ExpireAsync()
        {
            var ticket = (await options.SessionStore!.RetrieveAsync(key))!;
            ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
            await options.SessionStore.RenewAsync(key, ticket);
        }
        await ExpireAsync();
        using var first = Client(host, cookie);
        using var second = Client(host, cookie);
        var responses = await Task.WhenAll(first.GetAsync("/api/v1/auth/me"), second.GetAsync("/api/v1/auth/me"));
        foreach (var response in responses) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, issuer.RefreshCount);
        var refreshed = (await options.SessionStore!.RetrieveAsync(key))!;
        Assert.Equal("refresh-2", refreshed.Properties.GetTokenValue("refresh_token"));
        await ExpireAsync();
        issuer.RejectRefresh = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal("refresh-2", issuer.LastRefreshToken);
        Assert.Null(await options.SessionStore.RetrieveAsync(key));
    }

    [Fact]
    public async Task A_late_cookie_response_preserves_rotated_tokens_and_the_next_refresh()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var ticket = (await options.SessionStore!.RetrieveAsync(key))!;
        ticket.Properties.IssuedUtc = TimeProvider.System.GetUtcNow().AddDays(-4);
        ticket.Properties.ExpiresUtc = TimeProvider.System.GetUtcNow().AddDays(3);
        await options.SessionStore.RenewAsync(key, ticket);
        using var browser = Client(host, cookie);
        var probe = host.Services.GetRequiredService<AccessTokenProbe>();
        var earlier = browser.GetAsync(AccessTokenProbe.Path + "?wait=true");
        await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            ticket = (await options.SessionStore.RetrieveAsync(key))!;
            ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
            await options.SessionStore.RenewAsync(key, ticket);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
            var rotated = (await options.SessionStore.RetrieveAsync(key))!.Properties.GetTokenValue("access_token");
            probe.Continue.SetResult();
            Assert.Equal(HttpStatusCode.OK, (await earlier).StatusCode);
            var final = (await options.SessionStore.RetrieveAsync(key))!;
            Assert.Equal(rotated, final.Properties.GetTokenValue("access_token"));
            Assert.Equal("refresh-2", final.Properties.GetTokenValue("refresh_token"));
            final.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
            await options.SessionStore.RenewAsync(key, final);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal("refresh-2", issuer.LastRefreshToken);
        }
        finally { probe.Continue.TrySetResult(); }
    }

    [Theory]
    [InlineData(1, 503, "temporarily_unavailable", 200)]
    [InlineData(71, 503, "temporarily_unavailable", 401)]
    [InlineData(71, 200, null, 200)]
    [InlineData(1, 400, "temporarily_unavailable", 200)]
    [InlineData(1, 400, "server_error", 200)]
    [InlineData(1, 503, "invalid_client", 401)]
    [InlineData(1, 400, "invalid_grant", 401)]
    [InlineData(1, 400, "unauthorized_client", 401)]
    [InlineData(1, 429, null, 200)]
    [InlineData(1, 408, null, 200)]
    [InlineData(1, 502, null, 200)]
    public async Task Refresh_grace_limits_only_unavailable_identity_and_retries_are_throttled(int minutesExpired, int issuerStatus, string? oauthError, int expected)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var ticket = (await options.SessionStore!.RetrieveAsync(key))!;
        ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddMinutes(-minutesExpired).ToString("o"));
        await options.SessionStore.RenewAsync(key, ticket);
        issuer.RefreshStatus = (HttpStatusCode)issuerStatus;
        issuer.RefreshError = oauthError;
        using var browser = Client(host, cookie);
        Assert.Equal((HttpStatusCode)expected, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        if (expected == 200)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal(1, issuer.RefreshCount);
            if (issuerStatus == 200) return;

            // 首次失败很快重试一次，仍失败才拉长到 30 秒
            await PassRetryDelayAsync(host, key, maxSeconds: 5);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal(2, issuer.RefreshCount);
            Assert.InRange(await RetryDelayAsync(host, key), 20, 30);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_the_remote_timeout_uses_grace_while_request_cancellation_keeps_retry_state_clear(bool cancelRequest)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var ticket = (await options.SessionStore!.RetrieveAsync(key))!;
        ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
        await options.SessionStore.RenewAsync(key, ticket);
        issuer.RefreshStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        issuer.ContinueRefresh = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        using var browser = Client(host, cookie);
        var response = browser.GetAsync("/api/v1/auth/me", cancellation.Token);
        await issuer.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (cancelRequest)
        {
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => response);
        }
        else
            Assert.Equal(HttpStatusCode.OK, (await response.WaitAsync(TimeSpan.FromSeconds(20))).StatusCode);
        Assert.NotNull(await options.SessionStore.RetrieveAsync(key));
        issuer.RefreshStarted = null;
        issuer.ContinueRefresh.TrySetResult(true);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(cancelRequest ? 2 : 1, issuer.RefreshCount);
        if (cancelRequest) return;

        // 签发方已兑换、只是响应超时：重试仍带旧令牌，超时与等待相加要留在 30 秒的复用宽限内
        await PassRetryDelayAsync(host, key, maxSeconds: 5);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal("refresh-1", issuer.LastRefreshToken);
        Assert.Equal("refresh-2", (await options.SessionStore.RetrieveAsync(key))!.Properties.GetTokenValue("refresh_token"));
    }

    private static async Task<double> RetryDelayAsync(WebApplicationFactory<Program> host, string key)
    {
        var retryAt = await host.Services.GetRequiredService<IDistributedCache>().GetStringAsync(key + ":refresh:retry");
        return (DateTimeOffset.Parse(retryAt!, CultureInfo.InvariantCulture) - TimeProvider.System.GetUtcNow()).TotalSeconds;
    }

    /// <summary>核对重试间隔不超过上限，再把重试时刻改到过去，不真等。</summary>
    private static async Task PassRetryDelayAsync(WebApplicationFactory<Program> host, string key, double maxSeconds)
    {
        Assert.InRange(await RetryDelayAsync(host, key), 0, maxSeconds);
        await host.Services.GetRequiredService<IDistributedCache>().SetStringAsync(key + ":refresh:retry",
            TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
    }

    [Theory]
    [InlineData(".AspNetCore.Correlation.")]
    [InlineData(".AspNetCore.OpenIdConnect.Nonce.")]
    public async Task Login_challenge_issues_cookies_valid_for_one_hour(string cookiePrefix)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        using var browser = Client(host);
        var started = DateTimeOffset.UtcNow;
        using var challenge = await browser.GetAsync("/api/v1/auth/login");
        AuthorizationRequest(challenge);

        var header = Assert.Single(challenge.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(cookiePrefix, StringComparison.Ordinal));
        var cookie = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(header);
        Assert.NotNull(cookie.Expires);
        Assert.InRange(cookie.Expires.Value, started.AddHours(1).AddSeconds(-1), DateTimeOffset.UtcNow.AddHours(1));
    }

    [Fact]
    public async Task Missing_correlation_cannot_create_a_session_and_cross_origin_writes_are_rejected()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        using var browser = Client(host);
        var challenge = await browser.GetAsync("/api/v1/auth/login");
        var query = AuthorizationRequest(challenge);
        issuer.Nonce = query["nonce"];
        using var callback = await browser.GetAsync(SignInCallback(query["state"]));
        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        Assert.Equal("/auth/sign-in-failed?reason=expired", callback.Headers.Location?.OriginalString);
        Assert.False(callback.Headers.TryGetValues("Set-Cookie", out var values) && values.Any(value => value.StartsWith(ProjectWebApplicationFactory.SessionCookieName + "=")));
        var cookie = await LoginAsync(host, issuer);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("Origin", "https://untrusted.test");
        using var forbidden = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("application/problem+json", forbidden.Content.Headers.ContentType?.MediaType);
        Assert.Equal(403, (await forbidden.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Sign_out_posts_the_identity_token_hint_to_the_issuer_instead_of_the_address_bar()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var idToken = (await options.SessionStore!.RetrieveAsync(key))!.Properties.GetTokenValue("id_token");
        using var browser = Client(host, cookie);

        using var response = await browser.PostAsync("/api/v1/auth/logout", null);

        var form = await FormPostAsync(response, Issuer.Address + "logout");
        Assert.Equal(idToken, form["id_token_hint"]);
        Assert.Equal("resource-test", form["client_id"]);
        Assert.Equal("https://localhost/api/v1/auth/signout", form["post_logout_redirect_uri"]);
        Assert.Null(await options.SessionStore.RetrieveAsync(key));

        // 退出表单由本服务接管输出，仍须带上官方格式的受保护 state，退出回调据此取回最终落点
        var oidc = host.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(AuthenticationSchemeNames.OpenIdConnect);
        Assert.Equal("https://localhost/", oidc.StateDataFormat.Unprotect(form["state"])?.RedirectUri);
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var callback = await browser.GetAsync("/api/v1/auth/signout?state=" + Uri.EscapeDataString(form["state"]));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("https://localhost/", callback.Headers.Location?.AbsoluteUri);
    }

    /// <summary>
    /// 退出先结束本地会话，再去 Identity 结束 SSO：两步之间（以及 end-session 没走完时）SSO 仍在。
    /// 同一浏览器的另一个标签页此时因 401 自动登录，挑战必须要求重新认证，不能被 SSO 静默放行。
    /// </summary>
    [Fact]
    public async Task Explicit_sign_out_marks_the_browser_so_the_next_challenge_requires_login()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        using var browser = Client(host, cookie);
        using var logout = await browser.PostAsync("/api/v1/auth/logout", null);

        var header = Assert.Single(logout.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(SignedOutCookieName + "=", StringComparison.Ordinal));
        var marker = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(header);
        Assert.True(marker.HttpOnly);
        Assert.True(marker.Secure);
        Assert.Equal("/", marker.Path.Value);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, marker.SameSite);
        // 浏览器重开后 Identity 的「保持登录」会话可能仍在，标记须撑过它的最长档
        Assert.Equal(TimeSpan.FromDays(365), marker.MaxAge);

        using var otherTab = Client(host, header.Split(';')[0]);
        using var challenge = await otherTab.GetAsync("/api/v1/auth/login?returnUrl=/workspace");
        Assert.Equal("login", AuthorizationRequest(challenge)["prompt"]);
    }

    /// <summary>
    /// 退出后先在 Identity 重新登录、再回到本服务的人不用再登一次：挑战只要求认证晚于退出时刻。
    /// 分不清先后时（刚退出、旧标记、解析不出或在将来的时刻）仍要求重新登录。
    /// </summary>
    [Theory]
    [InlineData(3600, false)]
    [InlineData(40, false)]
    [InlineData(5, true)]
    [InlineData(-600, true)]
    [InlineData(null, true)]
    public async Task A_sign_out_only_rejects_authentication_that_happened_before_it(int? secondsAgo, bool requiresLogin)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var browser = Client(host, SignedOutCookieName + "=" + (secondsAgo is { } ago ? (before - ago).ToString() : "1"));

        using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");

        var query = AuthorizationRequest(challenge);
        Assert.Equal(requiresLogin, query.ContainsKey("prompt"));
        Assert.Equal(!requiresLogin, query.ContainsKey("max_age"));
        if (!requiresLogin)
            Assert.InRange(long.Parse(query["max_age"]), secondsAgo!.Value, secondsAgo.Value + DateTimeOffset.UtcNow.ToUnixTimeSeconds() - before);
    }

    /// <summary>二次验证的挑战自带 max_age：与退出标记同时存在时取较小的，哪一边都不放宽。</summary>
    [Theory]
    [InlineData(3600, 120, 120)]
    [InlineData(60, 300, 60)]
    public async Task A_sign_out_marker_never_relaxes_the_step_up_window(int signedOutSecondsAgo, int stepUpMaxAge, int expected)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var browser = Client(host, $"{cookie}; {SignedOutCookieName}={before - signedOutSecondsAgo}");

        using var challenge = await browser.GetAsync($"/api/v1/auth/login?returnUrl=/workspace&stepUp=true&maxAge={stepUpMaxAge}");

        Assert.InRange(long.Parse(AuthorizationRequest(challenge)["max_age"]), expected, expected + DateTimeOffset.UtcNow.ToUnixTimeSeconds() - before);
    }

    /// <summary>会话自然过期等没有显式退出的自动登录，照常由 SSO 静默放行。</summary>
    [Fact]
    public async Task A_challenge_without_an_explicit_sign_out_does_not_force_login()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        using var browser = Client(host);

        using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");

        Assert.False(AuthorizationRequest(challenge).ContainsKey("prompt"));
    }

    [Fact]
    public async Task Signing_in_after_an_explicit_sign_out_clears_the_marker()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var marker = SignedOutCookieName + "=1";
        using var browser = Client(host, marker);
        using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");
        var query = AuthorizationRequest(challenge);
        issuer.Nonce = query["nonce"];
        using var request = new HttpRequestMessage(HttpMethod.Get, SignInCallback(query["state"]));
        request.Headers.Add("Cookie", marker + "; " + ExternalCookies(challenge));

        using var callback = await Client(host).SendAsync(request);

        Assert.Equal("/workspace", callback.Headers.Location?.OriginalString);
        var cleared = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(Assert.Single(callback.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(SignedOutCookieName + "=", StringComparison.Ordinal)));
        Assert.True(cleared.Expires < DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// OIDC 处理器在 OnTokenValidated 之后才校验 nonce 等协议参数：在那之后失败的登录，不能连带清掉标记，
    /// 否则下一次登录又会被 SSO 静默放行。只有会话真正签发成功才清除。
    /// </summary>
    [Fact]
    public async Task A_sign_in_failing_after_token_validation_keeps_the_marker()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var marker = SignedOutCookieName + "=1";
        using var browser = Client(host, marker);
        using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");
        var query = AuthorizationRequest(challenge);
        issuer.Nonce = "not-the-issued-nonce";
        using var request = new HttpRequestMessage(HttpMethod.Get, SignInCallback(query["state"]));
        request.Headers.Add("Cookie", marker + "; " + ExternalCookies(challenge));

        using var callback = await Client(host).SendAsync(request);

        Assert.Equal("/auth/sign-in-failed?reason=error", callback.Headers.Location?.OriginalString);
        Assert.False(callback.Headers.TryGetValues("Set-Cookie", out var issued) &&
            issued.Any(value => value.StartsWith(SignedOutCookieName + "=", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 退出表单由本服务接管输出，官方管线在封装前保存调用方 state 的那一步也要照做：
    /// 生成项目包装退出事件写入的 state 须随受保护 state 带回，不能被覆盖。
    /// </summary>
    [Fact]
    public async Task Sign_out_keeps_a_caller_state_inside_the_protected_state()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<OpenIdConnectOptions>(AuthenticationSchemeNames.OpenIdConnect, options =>
            {
                var produced = options.Events.OnRedirectToIdentityProviderForSignOut;
                options.Events.OnRedirectToIdentityProviderForSignOut = context =>
                {
                    context.ProtocolMessage.State = "caller-state";
                    return produced(context);
                };
            })));
        var cookie = await LoginAsync(host, issuer);
        using var browser = Client(host, cookie);

        using var response = await browser.PostAsync("/api/v1/auth/logout", null);

        var form = await FormPostAsync(response, Issuer.Address + "logout");
        var oidc = host.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(AuthenticationSchemeNames.OpenIdConnect);
        var properties = oidc.StateDataFormat.Unprotect(form["state"]);
        Assert.Equal("caller-state", properties?.Items[OpenIdConnectDefaults.UserstatePropertiesKey]);
        Assert.Equal("https://localhost/", properties?.RedirectUri);
    }

    [Theory]
    [InlineData("state", "expired")]
    [InlineData("missing-state", "expired")]
    [InlineData("correlation", "expired")]
    [InlineData("denied", "denied")]
    [InlineData("token", "error")]
    public async Task Production_remote_failure_redirects_to_the_matching_page(string failure, string reason)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer { RejectCode = failure == "token" };
        using var host = Host(factory, issuer);
        using var browser = Client(host);
        using var challenge = await browser.GetAsync("/api/v1/auth/login");
        var query = AuthorizationRequest(challenge);
        issuer.Nonce = query["nonce"];
        var callback = failure switch
        {
            "denied" => QueryHelpers.AddQueryString("/api/v1/auth/signin?error=access_denied", "state", query["state"].ToString()),
            "missing-state" => "/api/v1/auth/signin?code=test-code",
            "state" => SignInCallback("invalid"),
            _ => SignInCallback(query["state"])
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, callback);
        if (failure != "correlation")
        {
            request.Headers.Add("Cookie", ExternalCookies(challenge));
        }
        using var response = await browser.SendAsync(request);

        Assert.True(response.StatusCode == HttpStatusCode.Found,
            $"{(int)response.StatusCode} {response.Content.Headers.ContentType}: {await response.Content.ReadAsStringAsync()}");
        Assert.Equal($"/auth/sign-in-failed?reason={reason}", response.Headers.Location?.OriginalString);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var issued) && issued.Any(value => value.StartsWith(ProjectWebApplicationFactory.SessionCookieName + "=")));
    }

    [Fact]
    public async Task Valid_sessions_do_not_reacquire_the_refresh_lock_or_reread_the_ticket()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var probe = host.Services.GetRequiredService<RefreshLockProbe>();
        var cache = host.Services.GetRequiredService<TicketCacheProbe>();
        var initialReads = cache.TicketReads;
        using var browser = Client(host, cookie);
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => browser.GetAsync("/api/v1/auth/me")));
        foreach (var response in responses) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, probe.RefreshLocks);
        Assert.Equal(4, cache.TicketReads - initialReads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_lock_failure_rejects_the_session_instead_of_returning_500(bool cleanupUnavailable)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        var key = options.TicketDataFormat.Unprotect(cookie.Split('=', 2)[1])!.Principal.Claims.Single().Value;
        var ticket = (await options.SessionStore!.RetrieveAsync(key))!;
        ticket.Properties.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
        await options.SessionStore.RenewAsync(key, ticket);
        host.Services.GetRequiredService<RefreshLockProbe>().Unavailable = true;
        host.Services.GetRequiredService<RefreshLockProbe>().AllLocksUnavailable = cleanupUnavailable;
        using var browser = Client(host, cookie);
        using var response = await browser.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(ProjectWebApplicationFactory.SessionCookieName + "=;") && value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        if (!cleanupUnavailable) Assert.Null(await options.SessionStore.RetrieveAsync(key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_old_request_cannot_delete_a_new_sign_in(bool refreshFailure)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer { RejectRefresh = true };
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        using var oldScope = host.Services.CreateScope();
        using var newScope = host.Services.CreateScope();
        DefaultHttpContext Context(IServiceProvider services)
        {
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("localhost");
            context.Request.Headers.Cookie = cookie;
            return context;
        }
        var oldContext = Context(oldScope.ServiceProvider);
        var newContext = Context(newScope.ServiceProvider);
        var oldAuthentication = await oldContext.AuthenticateAsync(AuthenticationSchemeNames.SessionCookie);
        var newAuthentication = await newContext.AuthenticateAsync(AuthenticationSchemeNames.SessionCookie);
        Assert.True(oldAuthentication.Succeeded);
        Assert.True(newAuthentication.Succeeded);
        var options = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AuthenticationSchemeNames.SessionCookie);
        CookieValidatePrincipalContext? validation = null;
        Task? refresh = null;
        if (refreshFailure)
        {
            oldAuthentication.Properties!.UpdateTokenValue("expires_at", TimeProvider.System.GetUtcNow().AddSeconds(-1).ToString("o"));
            var oldKey = oldAuthentication.Properties.Items[DistributedTicketStore.TicketKeyProperty]!;
            await options.SessionStore!.RenewAsync(oldKey, oldAuthentication.Ticket!);
            issuer.RefreshStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            issuer.ContinueRefresh = new(TaskCreationOptions.RunContinuationsAsynchronously);
            validation = new CookieValidatePrincipalContext(oldContext,
                new AuthenticationScheme(AuthenticationSchemeNames.SessionCookie, null, typeof(CookieAuthenticationHandler)), options, oldAuthentication.Ticket!);
            refresh = oldScope.ServiceProvider.GetRequiredService<ResourceSessionRefresher>().ValidateAsync(validation);
            await issuer.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        await newContext.SignInAsync(AuthenticationSchemeNames.SessionCookie, newAuthentication.Principal!, newAuthentication.Properties);
        var replacement = newContext.Response.Headers.SetCookie.Single(value => value!.StartsWith(ProjectWebApplicationFactory.SessionCookieName + "="))!.Split(';')[0];
        var reference = options.TicketDataFormat.Unprotect(replacement.Split('=', 2)[1])!;
        var key = reference.Principal.Claims.Single().Value;
        if (refreshFailure)
        {
            issuer.ContinueRefresh!.SetResult(true);
            await refresh!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(validation!.Principal);
            Assert.Equal(1, issuer.RefreshCount);
        }
        else await oldContext.SignOutAsync(AuthenticationSchemeNames.SessionCookie);
        Assert.NotNull(await options.SessionStore!.RetrieveAsync(key));
        using var browser = Client(host, replacement);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/auth/me")).StatusCode);
        using var stale = Client(host, cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stale.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Step_up_login_requires_a_session_and_asks_for_multi_factor_within_the_policy_window()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        using (var anonymous = await Client(host).GetAsync("/api/v1/auth/login?stepUp=true"))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var cookie = await LoginAsync(host, issuer);

        // 有效期取被拒请求 403 里的 maxAge；缺失、非法或越界时取 5 分钟
        using var challenge = await Client(host, cookie).GetAsync("/api/v1/auth/login?stepUp=true&maxAge=120&returnUrl=/auth/step-up-complete");
        using var plain = await Client(host, cookie).GetAsync("/api/v1/auth/login");

        var query = AuthorizationRequest(challenge);
        Assert.Equal("mfa", query["acr_values"]);
        Assert.Equal("120", query["max_age"]);
        foreach (var maxAge in new[] { "", "&maxAge=abc", "&maxAge=0", "&maxAge=3601" })
        {
            using var fallback = await Client(host, cookie).GetAsync($"/api/v1/auth/login?stepUp=true{maxAge}&returnUrl=/auth/step-up-complete");
            Assert.Equal("300", AuthorizationRequest(fallback)["max_age"]);
        }
        var plainQuery = AuthorizationRequest(plain);
        Assert.False(plainQuery.ContainsKey("acr_values"));
        Assert.False(plainQuery.ContainsKey("max_age"));
    }

    /// <summary>验证标签页里认证中心的当前用户换了人：回调不签入，原会话照旧是原来的人，也不落到通知发起页的完成页。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Step_up_signs_in_only_the_same_user(bool anotherUser)
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = Host(factory, issuer);
        var cookie = await LoginAsync(host, issuer);
        var original = issuer.Subject;
        using var challenge = await Client(host, cookie).GetAsync("/api/v1/auth/login?stepUp=true&returnUrl=/auth/step-up-complete");
        var query = AuthorizationRequest(challenge);
        issuer.Nonce = query["nonce"];
        if (anotherUser) issuer.Subject = Guid.NewGuid().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Get, SignInCallback(query["state"]));
        request.Headers.Add("Cookie", cookie + "; " + ExternalCookies(challenge));

        using var callback = await Client(host).SendAsync(request);

        string session;
        if (anotherUser)
        {
            Assert.Equal("/auth/sign-in-failed?reason=error", callback.Headers.Location?.OriginalString);
            Assert.False(callback.Headers.TryGetValues("Set-Cookie", out var issued) && issued.Any(value =>
                value.StartsWith(ProjectWebApplicationFactory.SessionCookieName + "=", StringComparison.Ordinal)));
            session = cookie;
        }
        else
        {
            Assert.Equal("/auth/step-up-complete", callback.Headers.Location?.OriginalString);
            session = ProjectWebApplicationFactory.AssertSessionCookieContract(callback);
        }
        using var me = JsonDocument.Parse(await Client(host, session).GetStringAsync("/api/v1/auth/me"));
        Assert.Equal(original, me.RootElement.GetProperty("id").GetString());
    }
#if (TenantWorkspace)

    /// <summary>升阶后的会话换了本人访问令牌：已预热的工作区缓存不再命中，首次重发就交换出新令牌。</summary>
    [Fact]
    public async Task A_new_source_token_after_step_up_exchanges_a_fresh_workspace_token()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        using var issuer = new Issuer();
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System);
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true
        });
        async Task SignInAsync(string path)
        {
            using var challenge = await browser.GetAsync(path);
            var query = AuthorizationRequest(challenge);
            issuer.Nonce = query["nonce"];
            using var callback = await browser.GetAsync(SignInCallback(query["state"]));
            Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        }
        async Task<string> WorkspaceTokenAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AccessTokenProbe.Path);
            request.Headers.Add("X-Workspace", "acme");
            using var response = await browser.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }
        await SignInAsync("/api/v1/auth/login?returnUrl=/workspace");
        var first = await WorkspaceTokenAsync();
        Assert.Equal(first, await WorkspaceTokenAsync());

        await SignInAsync("/api/v1/auth/login?stepUp=true&returnUrl=/auth/step-up-complete");

        Assert.NotEqual(first, await WorkspaceTokenAsync());
        Assert.Equal(2, issuer.WorkspaceExchanges);
    }

    /// <summary>
    /// 工作区里被拒的请求：403 的 <c>maxAge</c> 是工作区令牌里该工作区租户的有效期（不是会话所在的宿主），带给登录入口作 <c>max_age</c>；
    /// 回调仍签入原本人会话，重发同一笔工作区写操作即通过（交换来的工作区令牌带上了新的 acr 与 auth_time）。
    /// </summary>
    [Fact]
    public async Task Step_up_from_a_workspace_uses_that_workspace_window_and_keeps_the_home_session()
    {
        using var factory = new ProjectWebApplicationFactory { UseProductionAuthentication = true };
        // 本人已有第二因子：不豁免，未完成多因素的工作区令牌一定被挑战；工作区有效期 3 分钟
        using var issuer = new Issuer { WorkspaceStepUp = (true, 180) };
        using var host = WorkspaceHost(factory, issuer, TimeProvider.System);
        var memberId = Guid.Parse(issuer.WorkspaceMemberId);
        await using (var scope = host.Services.CreateAsyncScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(issuer.WorkspaceTenantId))
            await scope.ServiceProvider.GetRequiredService<IPermissionGrantManager>()
                .GrantAsync(PermissionConstant.Users.ManageRoles, PermissionGrantProviderNames.User, issuer.WorkspaceMemberId);
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true
        });
        using (var login = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace"))
        {
            var query = AuthorizationRequest(login);
            issuer.Nonce = query["nonce"];
            using var callback = await browser.GetAsync(SignInCallback(query["state"]));
            Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        }
        async Task<HttpResponseMessage> ReplaceRolesInWorkspaceAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/users/{memberId}/roles")
            {
                Content = JsonContent.Create(new { roleIds = Array.Empty<Guid>() })
            };
            request.Headers.Add("X-Workspace", "acme");
            return await browser.SendAsync(request);
        }
        long maxAge;
        using (var rejected = await ReplaceRolesInWorkspaceAsync())
        {
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(SecurityErrorCodes.StepUpRequired, problem.GetProperty("code").GetString());
            maxAge = problem.GetProperty("maxAge").GetInt64();
        }
        Assert.Equal(180, maxAge);

        using var challenge = await browser.GetAsync($"/api/v1/auth/login?stepUp=true&maxAge={maxAge}&returnUrl=/auth/step-up-complete");
        var stepUp = AuthorizationRequest(challenge);
        Assert.Equal("180", stepUp["max_age"]);

        // 模拟签发方完成多因素：之后签发的本人令牌带 acr=mfa 与新的 auth_time，工作区交换原样带过去
        issuer.Nonce = stepUp["nonce"];
        issuer.MultiFactorAt = DateTimeOffset.UtcNow;
        using (var callback = await browser.GetAsync(SignInCallback(stepUp["state"])))
            Assert.Equal("/auth/step-up-complete", callback.Headers.Location?.OriginalString);
        using (var replayed = await ReplaceRolesInWorkspaceAsync())
            Assert.True(replayed.IsSuccessStatusCode, await replayed.Content.ReadAsStringAsync());
        using var me = JsonDocument.Parse(await browser.GetStringAsync("/api/v1/auth/me"));
        Assert.Equal(issuer.Subject, me.RootElement.GetProperty("id").GetString());
    }
#endif

    private static string ExternalCookies(HttpResponseMessage response) =>
        string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0]));

    /// <summary>登录挑战以 302 跳到签发方授权端点，授权码由回调地址的查询串带回：浏览器不渲染自动提交的中转页。</summary>
    private static Dictionary<string, string> AuthorizationRequest(HttpResponseMessage challenge)
    {
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var location = challenge.Headers.Location!;
        Assert.Equal(Issuer.Address + "authorize", location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        Assert.NotEqual("form_post", query.GetValueOrDefault("response_mode"));
        return query;
    }

    private static string SignInCallback(string state) =>
        "/api/v1/auth/signin" + QueryString.Create(new Dictionary<string, string?> { ["code"] = "test-code", ["state"] = state });

    /// <summary>退出请求以自动提交的表单 POST 发往签发方：id_token_hint 只在表单里，不在跳转地址上。</summary>
    private static async Task<Dictionary<string, string>> FormPostAsync(HttpResponseMessage response, string action)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var html = await response.Content.ReadAsStringAsync();
        var form = Regex.Match(html, "<form(?=[^>]*method=\"post\")[^>]*action=\"([^\"]+)\"",
            RegexOptions.IgnoreCase);
        Assert.True(form.Success, html);
        Assert.Equal(action, WebUtility.HtmlDecode(form.Groups[1].Value));
        return Regex.Matches(html, "<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\"")
            .ToDictionary(match => WebUtility.HtmlDecode(match.Groups[1].Value), match => WebUtility.HtmlDecode(match.Groups[2].Value));
    }

    private static WebApplicationFactory<Program> Host(ProjectWebApplicationFactory factory, Issuer issuer) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Authentication:Audience", "resource-api").ConfigureTestServices(services =>
        {
            services.AddSingleton<AccessTokenProbe>();
            services.AddSingleton<IStartupFilter>(provider => provider.GetRequiredService<AccessTokenProbe>());
            services.AddSingleton<RefreshLockProbe>();
            services.AddSingleton<IDistributedLock>(provider => provider.GetRequiredService<RefreshLockProbe>());
            services.AddSingleton<TicketCacheProbe>();
            services.AddSingleton<IDistributedCache>(provider => provider.GetRequiredService<TicketCacheProbe>());
            services.Configure<OpenIdConnectOptions>(AuthenticationSchemeNames.OpenIdConnect, options =>
            {
                options.BackchannelHttpHandler = issuer;
                options.Configuration = new OpenIdConnectConfiguration
                {
                    Issuer = Issuer.Address, AuthorizationEndpoint = Issuer.Address + "authorize", TokenEndpoint = Issuer.Address + "token",
                    EndSessionEndpoint = Issuer.Address + "logout"
                };
                options.Configuration.SigningKeys.Add(issuer.Key);
            });
            services.Configure<OpenIddictValidationOptions>(options =>
            {
                options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer.Address) };
                options.Configuration.SigningKeys.Add(issuer.Key);
            });
        }));

    // 经测试分支走一次真实请求：OpenIddict 验证要求认证中间件先为请求建好上下文，脱离管道的 HttpContext 认证不了
    private static async Task<string?> AccessTokenAsync(WebApplicationFactory<Program> host, string header, string value)
    {
        using var client = Client(host);
        using var request = new HttpRequestMessage(HttpMethod.Get, AccessTokenProbe.Path);
        request.Headers.TryAddWithoutValidation(header, value);
        using var response = await client.SendAsync(request);
        return response.StatusCode == HttpStatusCode.NoContent ? null : await response.Content.ReadAsStringAsync();
    }

    /// <summary>在生产管道前加一个测试分支：分支内先认证，再调用宿主登记的用户访问令牌读取器。</summary>
    private sealed class AccessTokenProbe : IStartupFilter
    {
        public const string Path = "/test/user-access-token";
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map(Path, branch =>
            {
                branch.UseAuthentication();
                branch.Run(async context =>
                {
                    if (context.Request.Query.ContainsKey("wait"))
                    {
                        Entered.TrySetResult();
                        await Continue.Task.WaitAsync(context.RequestAborted);
                    }
                    var token = await context.RequestServices.GetRequiredService<IUserAccessTokenAccessor>().GetAccessTokenAsync();
                    if (token is null) context.Response.StatusCode = StatusCodes.Status204NoContent;
                    else await context.Response.WriteAsync(token);
                });
            });
            next(app);
        };
    }

    private static HttpClient Client(WebApplicationFactory<Program> host, string? cookie = null)
    {
        var client = ProjectWebApplicationFactory.CreateProjectClient(host);
        client.BaseAddress = new Uri("https://localhost");
        if (cookie is not null) client.DefaultRequestHeaders.Add("Cookie", cookie);
        return client;
    }

    private static async Task<string> LoginAsync(WebApplicationFactory<Program> host, Issuer issuer)
    {
        using var browser = Client(host);
        using var challenge = await browser.GetAsync("/api/v1/auth/login?returnUrl=/workspace");
        var query = AuthorizationRequest(challenge);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        issuer.Nonce = query["nonce"];
        using var request = new HttpRequestMessage(HttpMethod.Get, SignInCallback(query["state"]));
        request.Headers.Add("Cookie", string.Join("; ", challenge.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0])));
        using var callback = await browser.SendAsync(request);
        Assert.True(callback.StatusCode == HttpStatusCode.Found, await callback.Content.ReadAsStringAsync());
        Assert.Equal("/workspace", callback.Headers.Location!.OriginalString);
        return ProjectWebApplicationFactory.AssertSessionCookieContract(callback);
    }

    private sealed class RefreshLockProbe(ILocalLock inner) : IDistributedLock
    {
        private int _refreshLocks;
        public int RefreshLocks => _refreshLocks;
        public bool Unavailable { get; set; }
        public bool AllLocksUnavailable { get; set; }
        public Task<ILockHandle> LockAsync(string key, CancellationToken cancellationToken = default)
        {
            if (key.EndsWith(":refresh", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _refreshLocks);
                if (Unavailable) throw new InvalidOperationException("Refresh lock unavailable.");
            }
            if (AllLocksUnavailable) throw new InvalidOperationException("Lock service unavailable.");
            return inner.LockAsync(key, cancellationToken);
        }
        public Task<ILockHandle?> TryLockAsync(string key, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            inner.TryLockAsync(key, timeout, cancellationToken);
    }

    private sealed class TicketCacheProbe : IDistributedCache
    {
        private readonly MemoryDistributedCache _inner = new(
            Options.Create(new MemoryDistributedCacheOptions()));
        private int _ticketReads;
        public int TicketReads => _ticketReads;
        public byte[]? Get(string key) => _inner.Get(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            if (key.StartsWith("auth-ticket:", StringComparison.Ordinal)) Interlocked.Increment(ref _ticketReads);
            return _inner.GetAsync(key, token);
        }
        public void Refresh(string key) => _inner.Refresh(key);
        public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);
        public void Remove(string key) => _inner.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => _inner.Set(key, value, options);
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
            _inner.SetAsync(key, value, options, token);
    }

    private sealed class Issuer : HttpMessageHandler
    {
        public const string Address = "https://identity.test/";
        public const string AccessTokenAcr = "access-token-acr";
        public RsaSecurityKey Key { get; } = new(RSA.Create(2048)) { KeyId = "oidc-test" };
        public string Subject { get; set; } = Guid.NewGuid().ToString();
        public string Username { get; set; } = "oidc-user";
        public string Email { get; set; } = "user@example.test";
        public string Nonce { get; set; } = "";
        public int RefreshCount { get; private set; }
        public string? LastRefreshToken { get; private set; }
        public bool RejectRefresh { get; set; }
        public HttpStatusCode RefreshStatus { get; set; } = HttpStatusCode.OK;
        public string? RefreshError { get; set; } = "temporarily_unavailable";
        public bool RejectCode { get; set; }
        public TaskCompletionSource<bool>? RefreshStarted { get; set; }
        public TaskCompletionSource<bool>? ContinueRefresh { get; set; }

#if (TenantWorkspace)
        public TimeProvider WorkspaceClock { get; set; } = TimeProvider.System;
        public int WorkspaceLifetime { get; set; } = 300;
        public int WorkspaceExchanges { get; private set; }
        public string? WorkspaceExchangeError { get; set; }
        public string WorkspaceMemberId { get; set; } = Guid.NewGuid().ToString();
        public Guid WorkspaceTenantId { get; } = Guid.NewGuid();
        /// <summary>模拟完成多因素的时刻：设置后签发的本人访问令牌带 <c>acr=mfa</c> 与这一刻的 <c>auth_time</c>。</summary>
        public DateTimeOffset? MultiFactorAt { get; set; }
        /// <summary>工作区令牌里的二次验证状态（本人有没有第二因子、工作区租户的有效期秒数）；不设时不带这些声明。</summary>
        public (bool HasSecondFactor, long MaxAgeSeconds)? WorkspaceStepUp { get; set; }
#endif
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
#if (TenantWorkspace)
            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/auth/me/workspaces")
                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { new { userId = WorkspaceMemberId, tenantId = WorkspaceTenantId, name = "acme", displayName = "Acme" } }) };
                return request.RequestUri!.AbsolutePath.EndsWith("ACME", StringComparison.Ordinal)
                    ? new(HttpStatusCode.OK) { Content = JsonContent.Create(new TenantConfiguration { Id = WorkspaceTenantId, Name = "acme", NormalizedName = "ACME", IsActive = true }) }
                    : new(HttpStatusCode.NoContent);
            }
#endif
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
#if (TenantWorkspace)
            if (form["grant_type"].ToString() is "urn:ietf:params:oauth:grant-type:token-exchange" or "client_credentials")
            {
                var workspace = form.TryGetValue("workspace", out var requestedWorkspace) ? requestedWorkspace.ToString() : "";
                if (!string.IsNullOrEmpty(workspace)) WorkspaceExchanges++;
                if (!string.IsNullOrEmpty(workspace) && WorkspaceExchangeError is { } exchangeError)
                    return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = exchangeError }) };
                var claims = new Dictionary<string, object> { ["sub"] = string.IsNullOrEmpty(workspace) ? Subject : WorkspaceMemberId, ["jti"] = Guid.NewGuid().ToString() };
                if (!string.IsNullOrEmpty(workspace))
                {
                    claims["home_sub"] = Subject; claims["tenant_id"] = WorkspaceTenantId.ToString();
                    // 与 Identity 一致：交换来的令牌沿用本人令牌的认证上下文（acr、auth_time）
                    var subjectToken = new JsonWebToken(form["subject_token"].ToString());
                    if (subjectToken.TryGetPayloadValue<string>("acr", out var subjectAcr)) claims["acr"] = subjectAcr;
                    if (subjectToken.TryGetPayloadValue<long>("auth_time", out var authTime)) claims["auth_time"] = authTime;
                    // 与 Identity 一致：二次验证状态按工作区租户重算，不沿用本人令牌
                    if (WorkspaceStepUp is { } stepUp)
                    {
                        claims["has_second_factor"] = stepUp.HasSecondFactor;
                        claims["step_up_enabled"] = true;
                        claims["step_up_max_age"] = stepUp.MaxAgeSeconds;
                    }
                }
                var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = Address, Audience = form.TryGetValue("audience", out var requestedAudience) && requestedAudience.ToString() is { Length: > 0 } audience ? audience : "identity-api", Claims = claims, TokenType = "at+jwt",
                    IssuedAt = DateTime.UtcNow, NotBefore = DateTime.UtcNow.AddSeconds(-5),
                    Expires = WorkspaceClock.GetUtcNow().AddSeconds(WorkspaceLifetime).UtcDateTime, SigningCredentials = new(Key, SecurityAlgorithms.RsaSha256)
                });
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = token, token_type = "Bearer", issued_token_type = "urn:ietf:params:oauth:token-type:access_token", expires_in = WorkspaceLifetime }) };
            }
#endif
            var refresh = form["grant_type"].ToString() == "refresh_token";
            if (refresh)
            {
                RefreshCount++;
                if (RefreshStarted is not null)
                {
                    RefreshStarted.SetResult(true);
                    await ContinueRefresh!.Task.WaitAsync(cancellationToken);
                }
                LastRefreshToken = form["refresh_token"].ToString();
                if (RefreshStatus != HttpStatusCode.OK) return new(RefreshStatus)
                { Content = RefreshError is null ? new StringContent("[]") : JsonContent.Create(new { error = RefreshError }) };
                if (RejectRefresh) return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            }
            else
            {
                Assert.False(string.IsNullOrEmpty(form["code_verifier"]));
                if (RejectCode) return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            }
            string Token(string audience, string type, Dictionary<string, object> claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Address, Audience = audience, Claims = claims, TokenType = type,
                IssuedAt = TimeProvider.System.GetUtcNow().UtcDateTime, NotBefore = TimeProvider.System.GetUtcNow().AddSeconds(-5).UtcDateTime,
                Expires = TimeProvider.System.GetUtcNow().AddMinutes(10).UtcDateTime, SigningCredentials = new(Key, SecurityAlgorithms.RsaSha256)
            });
            var accessClaims = new Dictionary<string, object>
            { ["sub"] = Subject, ["preferred_username"] = Username, ["email"] = Email, ["role"] = "operator", ["acr"] = AccessTokenAcr, ["jti"] = Guid.NewGuid().ToString() };
#if (TenantWorkspace)
            if (MultiFactorAt is { } verifiedAt) { accessClaims["acr"] = "mfa"; accessClaims["auth_time"] = verifiedAt.ToUnixTimeSeconds(); }
#endif
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                access_token = Token("resource-api", "at+jwt", accessClaims),
                // id_token 带一个与访问令牌不同的 acr 和一个专属声明：会话里出现它们，就说明主体混入了 id_token
                id_token = Token("resource-test", "JWT", new() { ["sub"] = Subject, ["nonce"] = Nonce, ["acr"] = "id-token-acr", ["id_token_only"] = "x" }),
                refresh_token = refresh ? "refresh-2" : "refresh-1", token_type = "Bearer", expires_in = 600
            }) };
        }
        protected override void Dispose(bool disposing) { if (disposing) Key.Rsa.Dispose(); base.Dispose(disposing); }
    }
}
#endif
