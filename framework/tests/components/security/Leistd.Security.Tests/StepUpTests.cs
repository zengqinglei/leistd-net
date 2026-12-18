using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Leistd.Security.AspNetCore;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Security.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Leistd.Security.Tests;

public sealed class StepUpTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("/minimal")]
    [InlineData("/attribute")]
    public async Task A_recent_multi_factor_session_is_allowed(string path)
    {
        await using var app = await StartAsync();
        using var response = await SendAsync(app, path, acr: "mfa", authAgeSeconds: 60);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_window_boundary_is_still_fresh()
    {
        await using var app = await StartAsync();
        using var response = await SendAsync(app, "/minimal", acr: "mfa", authAgeSeconds: 15 * 60);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("mfa", 15 * 60 + 1)]
    [InlineData("pwd", 60)]
    [InlineData(null, 60)]
    [InlineData("mfa", null)]
    public async Task A_stale_or_single_factor_session_is_rejected_with_the_error_code_before_the_endpoint_runs(string? acr, int? authAgeSeconds)
    {
        var executed = false;
        await using var app = await StartAsync(onExecuted: () => executed = true);
        using var response = await SendAsync(app, "/attribute", acr, authAgeSeconds);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(SecurityErrorCodes.StepUpRequired, await response.Content.ReadAsStringAsync());
        Assert.False(executed);
    }

    // auth_time 来自已验签的令牌，晚于本机时钟只可能是认证中心时钟偏快：按刚验证过放行，强制因子的端点同样。
    [Theory]
    [InlineData("/minimal")]
    [InlineData("/funding")]
    public async Task An_authentication_time_ahead_of_the_local_clock_counts_as_fresh(string path)
    {
        await using var app = await StartAsync();
        using var response = await SendAsync(app, path, acr: "mfa", authAgeSeconds: -120);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/minimal")]
    [InlineData("/funding")]
    public async Task A_malformed_authentication_time_is_not_fresh(string path)
    {
        await using var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, "https://localhost" + path);
        request.Headers.Add(TestAuthentication.UserHeader, "user-1");
        request.Headers.Add(TestAuthentication.AcrHeader, "mfa");
        request.Headers.Add(TestAuthentication.AuthTimeHeader, "2026-12-05T00:00:00Z");
        using var response = await app.GetTestClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_bearer_caller_gets_the_rfc_9470_challenge()
    {
        await using var app = await StartAsync(configure: options =>
        {
            options.Acr = "urn:example:loa:2";
            options.MaxAge = TimeSpan.FromMinutes(10);
        });
        using var response = await SendAsync(app, "/minimal", acr: "mfa", authAgeSeconds: 60, bearer: true);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(
            "Bearer error=\"insufficient_user_authentication\", error_description=\"A different authentication level is required\", acr_values=\"urn:example:loa:2\", max_age=600",
            Assert.Single(response.Headers.WwwAuthenticate).ToString());
    }

    [Theory]
    [InlineData("/minimal", HttpStatusCode.OK)]
    [InlineData("/funding", HttpStatusCode.Forbidden)]
    public async Task A_user_without_a_second_factor_is_exempt_unless_the_endpoint_requires_one(string path, HttpStatusCode expected)
    {
        await using var app = await StartAsync(hasSecondFactor: false);
        using var response = await SendAsync(app, path, acr: null, authAgeSeconds: 60);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("/minimal", HttpStatusCode.OK)]
    [InlineData("/funding", HttpStatusCode.Forbidden)]
    public async Task A_disabled_policy_waives_only_endpoints_that_do_not_require_a_factor(string path, HttpStatusCode expected)
    {
        await using var app = await StartAsync(configure: options => options.Enabled = false);
        using var response = await SendAsync(app, path, acr: null, authAgeSeconds: null);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task A_user_who_also_lacks_the_permission_gets_a_plain_forbidden_without_step_up()
    {
        await using var app = await StartAsync();
        using var response = await SendAsync(app, "/admin", acr: null, authAgeSeconds: null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(string.Empty, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_attribute_alone_still_requires_a_signed_in_user_when_the_policy_is_disabled()
    {
        await using var app = await StartAsync(configure: options => options.Enabled = false);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("https://localhost/attribute");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_anonymous_request_is_challenged_for_sign_in_not_step_up()
    {
        await using var app = await StartAsync();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("https://localhost/minimal");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    [Fact]
    public async Task A_host_policy_provider_replaces_the_options_default()
    {
        await using var app = await StartAsync(policy: new StepUpPolicy(true, TimeSpan.FromMinutes(1)));
        using var response = await SendAsync(app, "/minimal", acr: "mfa", authAgeSeconds: 120);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void A_fractional_window_is_rounded_up_to_whole_seconds_once_for_every_consumer()
        => Assert.Equal(TimeSpan.FromSeconds(1), new StepUpPolicy(true, TimeSpan.FromMilliseconds(500)).MaxAge);

    [Fact]
    public async Task An_empty_acr_fails_at_startup_with_the_option_name()
    {
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => StartAsync(configure: options => options.Acr = " "));
        Assert.Contains("StepUpOptions.Acr is required.", error.Failures);
    }

    [Fact]
    public async Task A_non_positive_max_age_fails_at_startup()
    {
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => StartAsync(configure: options => options.MaxAge = TimeSpan.Zero));
        Assert.Contains("StepUpOptions.MaxAge must be positive.", error.Failures);
    }

    [Fact]
    public void A_configuration_section_is_ignored_and_only_the_delegate_applies()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Leistd:Security:StepUp:Acr"] = "from-config" })
            .Build();
        StepUpOptions Resolve(Action<StepUpOptions>? configure)
        {
            using var provider = new ServiceCollection().AddSingleton<IConfiguration>(configuration)
                .AddStepUp(configure).BuildServiceProvider();
            return provider.GetRequiredService<IOptions<StepUpOptions>>().Value;
        }

        Assert.Equal("mfa", Resolve(null).Acr);
        Assert.Equal("loa2", Resolve(options => options.Acr = "loa2").Acr);
    }

    private static async Task<WebApplication> StartAsync(
        Action<StepUpOptions>? configure = null,
        bool hasSecondFactor = true,
        StepUpPolicy? policy = null,
        Action? onExecuted = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Services.AddFakeLogging();
        builder.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now));
        builder.Services.AddAuthentication(TestAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, null);
        builder.Services.AddAuthorization(options => options.AddPolicy("Admin", policy => policy.RequireClaim("role", "admin")));
        builder.Services.AddStepUp(configure);
        builder.Services.AddSingleton<ISecondFactorStatus>(new FixedSecondFactorStatus(hasSecondFactor));
        if (policy is not null) builder.Services.AddSingleton<IStepUpPolicyProvider>(new FixedPolicy(policy));
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, HostResultHandler>();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/minimal", () => { onExecuted?.Invoke(); return "ok"; }).RequireStepUp();
        app.MapGet("/attribute", [RequireStepUp] () => { onExecuted?.Invoke(); return "ok"; });
        app.MapGet("/funding", () => "ok").RequireStepUp(requireFactor: true);
        app.MapGet("/admin", [RequireStepUp, Authorize(Policy = "Admin")] () => "ok");
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> SendAsync(WebApplication app, string path, string? acr, int? authAgeSeconds, bool bearer = false)
    {
        var client = app.GetTestClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "https://localhost" + path);
        request.Headers.Add(TestAuthentication.UserHeader, "user-1");
        if (acr is not null) request.Headers.Add(TestAuthentication.AcrHeader, acr);
        if (authAgeSeconds is { } age) request.Headers.Add(TestAuthentication.AuthTimeHeader, (Now.ToUnixTimeSeconds() - age).ToString());
        if (bearer) request.Headers.Add("Authorization", "Bearer test");
        return client.SendAsync(request);
    }

    // 宿主的结果处理器：Bearer 写 RFC 9470 挑战，浏览器会话回 403 加错误码（真实宿主抛业务异常，由全局异常处理写出）。
    private sealed class HostResultHandler : IAuthorizationMiddlewareResultHandler
    {
        private readonly AuthorizationMiddlewareResultHandler defaultHandler = new();

        public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
        {
            if (context.FindStepUpChallenge(authorizeResult) is { } challenge)
            {
                if (context.Request.Headers.Authorization.Count > 0)
                {
                    await context.ChallengeStepUpAsync(challenge);
                    return;
                }

                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync(challenge.ErrorCode);
                return;
            }

            await defaultHandler.HandleAsync(next, context, policy, authorizeResult);
        }
    }

    private sealed class FixedSecondFactorStatus(bool value) : ISecondFactorStatus
    {
        public Task<bool> HasSecondFactorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(value);
    }

    private sealed class FixedPolicy(StepUpPolicy policy) : IStepUpPolicyProvider
    {
        public Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(policy);
    }

    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";
        public const string UserHeader = "X-Test-User";
        public const string AcrHeader = "X-Test-Acr";
        public const string AuthTimeHeader = "X-Test-Auth-Time";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var user)) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new("sub", user.ToString()) };
            if (Request.Headers.TryGetValue(AcrHeader, out var acr)) claims.Add(new Claim("acr", acr.ToString()));
            if (Request.Headers.TryGetValue(AuthTimeHeader, out var authTime)) claims.Add(new Claim("auth_time", authTime.ToString()));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
