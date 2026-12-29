using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Leistd.DependencyInjection.DynamicProxy.Registration;
using Leistd.ExceptionHandling.AspNetCore;
using Leistd.MultiTenancy.AspNetCore;
using Leistd.MultiTenancy.AspNetCore.Endpoints;
using Leistd.MultiTenancy.Context;
using Leistd.MultiTenancy.EntityFrameworkCore;
using Leistd.MultiTenancy.Management;
using Leistd.MultiTenancy.Management.Dtos;
using Leistd.UnitOfWork;
using Leistd.UnitOfWork.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Leistd.MultiTenancy.Tests.AspNetCore;

/// <summary>
/// 站点域名经真实管道定案租户，<c>by-host</c> 复用同一结论；<c>by-email-domain</c> 匿名发现登记了邮箱域名的启用租户。
/// </summary>
public sealed class SiteHostTenantResolveTests : IAsyncLifetime
{
    private const string Policy = "tenants";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private SqliteConnection _connection = default!;
    private IHost _host = default!;
    private HttpClient _client = default!;
    private TenantOutputDto _acme = default!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _host = await new HostBuilder()
            .UseServiceProviderFactory(new DynamicProxyServiceRegistrationCallbackFactory())
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddDbContext<TestDbContext>(options => options.UseSqlite(_connection));
                    services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
                    services.AddUnitOfWork();
                    services.AddUnitOfWorkEfCore();
                    services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                    services.AddMultiTenancy(options => options.DomainFormat = "{0}.example.com");
                    services.AddMultiTenancyEfCore<TestDbContext>();
                    services.AddTenantManagement();
                    services.AddGlobalExceptionHandler();
                    services.AddAuthorization(options => options.AddPolicy(Policy, policy => policy.RequireAssertion(_ => true)));
                })
                .Configure(app =>
                {
                    app.UseExceptionHandler();
                    app.UseRouting();
                    app.UseMultiTenancy();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapGet("/whoami", (ICurrentTenant tenant) => tenant.Id?.ToString() ?? "host");
                        endpoints.MapGroup("/tenants").MapTenantManagement(options =>
                        {
                            options.ReadPolicy = Policy;
                            options.CreatePolicy = Policy;
                            options.UpdatePolicy = Policy;
                            options.DeletePolicy = Policy;
                        });
                        endpoints.MapGroup("/tenants").MapTenantDiscovery();
                    });
                }))
            .StartAsync();

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureCreatedAsync();
        }

        var tenants = _host.Services.GetRequiredService<ITenantManagementService>();
        // 站点域名落在 DomainFormat 受管域内：精确登记优先于格式匹配
        _acme = await tenants.CreateAsync(new CreateTenantInputDto
        {
            Name = "acme",
            DisplayName = "Acme",
            SiteHosts = ["portal.a.test", "custom.example.com"],
            LoginEmailDomains = ["corp.test", "acme.test"]
        });
        await tenants.CreateAsync(new CreateTenantInputDto { Name = "globex", DisplayName = "Globex", LoginEmailDomains = ["corp.test"] });
        var paused = await tenants.CreateAsync(new CreateTenantInputDto
        {
            Name = "paused",
            SiteHosts = ["portal.paused.test"],
            LoginEmailDomains = ["corp.test"]
        });
        await tenants.SetActivationAsync(paused.Id, new UpdateTenantActivationInputDto { IsActive = false });

        _client = _host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
        await _connection.DisposeAsync();
    }

    /// <summary>主机名大小写与尾点不敏感；匿名请求头不能把请求从站点域名挪到别的租户。</summary>
    [Theory]
    [InlineData("portal.a.test")]
    [InlineData("PORTAL.A.Test.")]
    [InlineData("custom.example.com")]
    public async Task A_registered_site_host_resolves_its_tenant(string host)
    {
        using var request = Request(HttpMethod.Get, "/whoami", host);
        request.Headers.TryAddWithoutValidation("X-Tenant", "globex");

        var response = await _client.SendAsync(request);

        Assert.Equal(_acme.Id.ToString(), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unregistered_host_falls_through_to_the_rest_of_the_chain()
    {
        using var request = Request(HttpMethod.Get, "/whoami", "acme.example.com");
        var response = await _client.SendAsync(request);

        Assert.Equal(_acme.Id.ToString(), await response.Content.ReadAsStringAsync());
    }

    /// <summary>停用租户的站点域名与子域名命中停用租户一致：匿名 404，不暴露启用状态。</summary>
    [Fact]
    public async Task A_deactivated_tenants_site_host_is_not_found_for_anonymous_requests()
    {
        using var request = Request(HttpMethod.Get, "/whoami", "portal.paused.test");
        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task By_host_reports_the_site_host_tenant()
    {
        using var request = Request(HttpMethod.Get, "/tenants/by-host", "portal.a.test");
        var response = await _client.SendAsync(request);

        var body = await response.Content.ReadFromJsonAsync<TenantByHostOutputDto>(Json);
        Assert.Equal((HostTenantDecision.Tenant, "acme"), (body!.Decision, body.Tenant?.Name));
    }

    /// <summary>命中 0、1、多个都是 200、同一形状；停用租户不返回；非法输入与未登记不可区分。</summary>
    [Theory]
    [InlineData("corp.test", "acme,globex")]
    [InlineData("ACME.test", "acme")]
    [InlineData("unknown.test", "")]
    [InlineData("alice@corp.test", "")]
    [InlineData("", "")]
    public async Task Email_domain_discovery_returns_active_tenants_by_name(string domain, string expected)
    {
        var response = await _client.PostAsJsonAsync("/tenants/by-email-domain", new { domain });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<TenantsByEmailDomainOutputDto>(Json);
        Assert.Equal(expected, string.Join(',', body!.Tenants.Select(t => t.Name)));
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string host)
    {
        var request = new HttpRequestMessage(method, "http://localhost" + path);
        request.Headers.TryAddWithoutValidation("Host", host);
        return request;
    }

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ConfigureMultiTenancy();
    }
}
