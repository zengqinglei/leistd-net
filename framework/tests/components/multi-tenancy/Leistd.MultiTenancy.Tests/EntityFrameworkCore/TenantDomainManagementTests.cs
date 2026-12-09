using Leistd.EventBus.Abstractions;
using Leistd.ExceptionHandling;
using Leistd.MultiTenancy.EntityFrameworkCore;
using Leistd.MultiTenancy.EntityFrameworkCore.Entities;
using Leistd.MultiTenancy.Errors;
using Leistd.MultiTenancy.Exceptions;
using Leistd.MultiTenancy.Management;
using Leistd.MultiTenancy.Management.Dtos;
using Leistd.MultiTenancy.Stores;
using Leistd.TestBase.Doubles;
using Leistd.UnitOfWork;
using Leistd.UnitOfWork.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Leistd.MultiTenancy.Tests.EntityFrameworkCore;

/// <summary>
/// 租户站点域名与登录邮箱域名的管理与查询：经管理用例写入、规范化去重、整组替换；
/// 站点域名全平台唯一、邮箱域名可共用由关系型唯一索引保证；租户与域名在同一事务里写，冲突整体回滚。
/// </summary>
public sealed class TenantDomainManagementTests : IAsyncLifetime
{
    private readonly RecordingEventBus _events = new();
    private ServiceProvider _provider = default!;
    private SqliteConnection _connection = default!;
    private ITenantManagementService _service = default!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<TestDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        // 宿主默认非事务时，管理用例仍须自己开事务，回滚用例才证明得了这一点
        services.AddUnitOfWork(options => options.IsTransactional = false);
        services.AddUnitOfWorkEfCore();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddMultiTenancyEfCore<TestDbContext>();
        services.AddTenantManagement();
        services.AddSingleton<ILocalEventBus>(_events);

        _provider = services.BuildServiceProvider();
        await using (var scope = _provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureCreatedAsync();
        }

        _service = _provider.GetRequiredService<ITenantManagementService>();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Domains_are_saved_normalized_and_deduplicated_with_the_tenant()
    {
        var created = await _service.CreateAsync(new CreateTenantInputDto
        {
            Name = "acme",
            SiteHosts = ["Portal.Acme.Test.", "portal.acme.test"],
            LoginEmailDomains = ["Corp.Test", " corp.test "]
        });

        Assert.Equal(["portal.acme.test"], created.SiteHosts);
        Assert.Equal(["corp.test"], created.LoginEmailDomains);
        var page = await _service.GetPagedAsync(new GetTenantPagedInputDto());
        Assert.Equal(["portal.acme.test"], Assert.Single(page.Items).SiteHosts);
    }

    /// <summary>更新时两组各自判断：<c>null</c> 保留、空数组清空、有值整组替换。</summary>
    [Fact]
    public async Task Each_domain_list_is_kept_when_null_cleared_when_empty_and_replaced_otherwise()
    {
        var tenant = await _service.CreateAsync(new CreateTenantInputDto
        {
            Name = "acme",
            SiteHosts = ["portal.acme.test"],
            LoginEmailDomains = ["corp.test"]
        });

        var updated = await _service.UpdateAsync(tenant.Id, new UpdateTenantInputDto
        {
            Name = "acme",
            SiteHosts = ["www.acme.test", "portal.acme.test"],
            LoginEmailDomains = null
        });
        Assert.Equal(["portal.acme.test", "www.acme.test"], updated.SiteHosts);
        Assert.Equal(["corp.test"], updated.LoginEmailDomains);

        var cleared = await _service.UpdateAsync(tenant.Id, new UpdateTenantInputDto { Name = "acme", LoginEmailDomains = [] });
        Assert.Equal(["portal.acme.test", "www.acme.test"], cleared.SiteHosts);
        Assert.Empty(cleared.LoginEmailDomains);
    }

    /// <summary>站点域名撞他租户：409 码，且同一次更新里的显示名与域名改动全部回滚，不发事件。</summary>
    [Fact]
    public async Task A_taken_site_host_rolls_back_the_whole_update()
    {
        await _service.CreateAsync(new CreateTenantInputDto { Name = "globex", SiteHosts = ["portal.a.test"] });
        var acme = await _service.CreateAsync(new CreateTenantInputDto
        {
            Name = "acme",
            DisplayName = "Acme",
            SiteHosts = ["acme.test"],
            LoginEmailDomains = ["corp.test"]
        });
        _events.Published.Clear();

        var error = await Assert.ThrowsAsync<DuplicateTenantSiteHostException>(() => _service.UpdateAsync(acme.Id, new UpdateTenantInputDto
        {
            Name = "acme",
            DisplayName = "Renamed",
            SiteHosts = ["PORTAL.A.TEST"],
            LoginEmailDomains = []
        }));

        Assert.Equal((MultiTenancyErrorCodes.SiteHostTaken, "portal.a.test"), (error.Code, error.Host));
        var readBack = await _service.GetAsync(acme.Id);
        Assert.Equal(("Acme", "acme.test", "corp.test"),
            (readBack.DisplayName, Assert.Single(readBack.SiteHosts), Assert.Single(readBack.LoginEmailDomains)));
        Assert.Empty(_events.Published);
    }

    /// <summary>创建时站点域名冲突同样整体回滚：租户不会以停用态残留下来占住名字。</summary>
    [Fact]
    public async Task A_taken_site_host_on_creation_leaves_no_tenant_behind()
    {
        await _service.CreateAsync(new CreateTenantInputDto { Name = "globex", SiteHosts = ["portal.a.test"] });

        await Assert.ThrowsAsync<DuplicateTenantSiteHostException>(
            () => _service.CreateAsync(new CreateTenantInputDto { Name = "acme", SiteHosts = ["portal.a.test"] }));

        Assert.Equal(["globex"], (await _service.GetPagedAsync(new GetTenantPagedInputDto())).Items.Select(t => t.Name));
    }

    [Theory]
    [InlineData(TenantDomainKind.SiteHost, MultiTenancyErrorCodes.SiteHostInvalid)]
    [InlineData(TenantDomainKind.LoginEmailDomain, MultiTenancyErrorCodes.LoginEmailDomainInvalid)]
    public async Task An_invalid_domain_is_rejected_with_its_kind_code(TenantDomainKind kind, string code)
    {
        var tenant = await _service.CreateAsync(new CreateTenantInputDto { Name = "acme" });
        string[] invalid = ["portal.a.test:8443"];

        var error = await Assert.ThrowsAsync<BusinessException>(() => _service.UpdateAsync(tenant.Id, new UpdateTenantInputDto
        {
            Name = "acme",
            SiteHosts = kind == TenantDomainKind.SiteHost ? invalid : null,
            LoginEmailDomains = kind == TenantDomainKind.LoginEmailDomain ? invalid : null
        }));

        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task More_than_the_per_kind_limit_is_a_validation_error()
    {
        var input = new CreateTenantInputDto
        {
            Name = "acme",
            SiteHosts = [.. Enumerable.Range(0, TenantDomainNames.MaxCountPerKind + 1).Select(i => $"h{i}.acme.test")]
        };

        var error = await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => _service.CreateAsync(input));

        Assert.Contains(nameof(CreateTenantInputDto.SiteHosts), error.ValidationResult.MemberNames);
    }

    [Fact]
    public async Task Deleting_a_tenant_releases_its_site_host()
    {
        var acme = await _service.CreateAsync(new CreateTenantInputDto { Name = "acme", SiteHosts = ["portal.a.test"] });

        await _service.DeleteAsync(acme.Id);
        var globex = await _service.CreateAsync(new CreateTenantInputDto { Name = "globex", SiteHosts = ["portal.a.test"] });

        Assert.Equal(globex.Id, await Store().FindTenantIdBySiteHostAsync("portal.a.test"));
    }

    /// <summary>站点域名查找不过滤停用（由中间件统一拒绝）；邮箱域名发现只给启用租户，按名称排序。</summary>
    [Fact]
    public async Task Lookups_by_site_host_and_login_email_domain()
    {
        await _service.CreateAsync(new CreateTenantInputDto { Name = "zeta", DisplayName = "Zeta", LoginEmailDomains = ["corp.test"] });
        await _service.CreateAsync(new CreateTenantInputDto { Name = "alpha", DisplayName = "Alpha", LoginEmailDomains = ["corp.test"] });
        var paused = await _service.CreateAsync(new CreateTenantInputDto
        {
            Name = "paused",
            SiteHosts = ["portal.paused.test"],
            LoginEmailDomains = ["corp.test"]
        });
        await _service.SetActivationAsync(paused.Id, new UpdateTenantActivationInputDto { IsActive = false });

        var found = await Store().FindTenantsByLoginEmailDomainAsync("corp.test");

        Assert.Equal([("alpha", "Alpha"), ("zeta", "Zeta")], found.Select(t => (t.Name, t.DisplayName!)));
        Assert.Empty(await Store().FindTenantsByLoginEmailDomainAsync("other.test"));
        Assert.Equal(paused.Id, await Store().FindTenantIdBySiteHostAsync("portal.paused.test"));
        Assert.Null(await Store().FindTenantIdBySiteHostAsync("corp.test"));
    }

    /// <summary>唯一性落在数据库索引上：站点域名跨租户冲突，邮箱域名跨租户可共用，同租户同名只有一行。</summary>
    /// <remarks>绕过管理器的预检直接写库，证明并发落败时有索引兜底，而不是靠应用层查询。</remarks>
    [Theory]
    [InlineData(TenantDomainKind.SiteHost, false, false)]
    [InlineData(TenantDomainKind.LoginEmailDomain, false, true)]
    [InlineData(TenantDomainKind.LoginEmailDomain, true, false)]
    public async Task The_unique_indexes_enforce_domain_ownership(TenantDomainKind kind, bool sameTenant, bool allowed)
    {
        var acme = await _service.CreateAsync(new CreateTenantInputDto { Name = "acme" });
        var globex = await _service.CreateAsync(new CreateTenantInputDto { Name = "globex" });

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        db.AddRange(
            new TenantDomainRecord { TenantId = acme.Id, Kind = kind, Name = "shared.test" },
            new TenantDomainRecord { TenantId = sameTenant ? acme.Id : globex.Id, Kind = kind, Name = "shared.test" });

        if (allowed)
        {
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.Set<TenantDomainRecord>().CountAsync());
        }
        else
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    private ITenantDomainStore Store() => _provider.GetRequiredService<ITenantDomainStore>();

    private sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ConfigureMultiTenancy();
    }
}
