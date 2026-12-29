using Leistd.BackgroundJobs.Recurring;
using Leistd.EventBus.EventHandlers;
using Leistd.Security.Users;
using Leistd.Settings.Definitions;
using Leistd.Settings.Stores;
using Leistd.Settings.Events;
using Leistd.Settings.Hosting;
using Leistd.Settings.Hosting.Runtime;
using Leistd.Settings.Tests.Core;
using Leistd.TestBase.Doubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;
using Leistd.Settings.Tests.TestDoubles;
using Leistd.Lock.Memory;
using Leistd.UnitOfWork;

namespace Leistd.Settings.Tests.Hosting;

/// <summary>宿主级设置经配置源覆盖部署配置：消费方读 <c>IOptionsMonitor</c>，默认值是部署基线，整组不合规时沿用上一组。</summary>
public sealed class HostSettingsTests : IDisposable
{
    private readonly FakeSettingStore _store = new();
    private readonly EphemeralDataProtectionProvider _dataProtection = new();
    private readonly IHost _host;

    public HostSettingsTests()
    {
        _host = Build(attach: true);
    }

    public void Dispose() => _host.Dispose();

    /// <summary>默认值取部署配置并按定义归一：清除设置要回到部署基线，而不是回到一个写死的值。</summary>
    [Fact]
    public void Bound_settings_default_to_the_normalized_deployment_baseline()
    {
        var definitions = _host.Services.GetRequiredService<ISettingDefinitionManager>();

        Assert.Equal("Warning", definitions.GetOrNull("Demo.Level")!.DefaultValue);
        Assert.Equal("true", definitions.GetOrNull("Demo.Enabled")!.DefaultValue);
        Assert.Equal("90", definitions.GetOrNull("Demo.Days")!.DefaultValue);
        Assert.Equal("fallback", definitions.GetOrNull("Demo.Missing")!.DefaultValue);
        // 口令不该作为默认值下发到界面
        Assert.Null(definitions.GetOrNull("Demo.Password")!.DefaultValue);
    }

    [Fact]
    public async Task A_stored_value_overrides_the_bound_configuration_key()
    {
        _store.Host["Demo.Level"] = "Debug";

        await ApplyAsync();

        Assert.Equal("Debug", Options.Level);
        // 基线不受覆盖值影响：否则界面上的默认值会随当前值变化
        Assert.Equal("Warning", _host.Services.GetRequiredService<ISettingDefinitionManager>().GetOrNull("Demo.Level")!.DefaultValue);
    }

    // 设置改为只读之前留下的旧行不再遮住部署配置：有没有旧行，生效的都是部署配置
    [Fact]
    public async Task A_stale_row_of_a_read_only_setting_leaves_the_deployment_configuration_in_effect()
    {
        _store.Host["Demo.Level"] = "Debug";
        using var host = Build(attach: true, readOnlyLevel: true);
        await using var scope = host.Services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<HostSettingApplier>().ApplyAsync();

        Assert.Equal("warning", host.Services.GetRequiredService<IOptionsMonitor<DemoOptions>>().CurrentValue.Level);
    }

    [Fact]
    public async Task Clearing_the_setting_returns_to_the_deployment_configuration()
    {
        _store.Host["Demo.Level"] = "Debug";
        await ApplyAsync();
        _store.Host.Remove("Demo.Level");

        await ApplyAsync();

        Assert.Equal("warning", Options.Level);
    }

    /// <summary>新值让选项校验不过时整组不生效：消费方始终取到合规的值，而不是每次取值都抛异常。</summary>
    [Fact]
    public async Task A_set_that_fails_options_validation_keeps_the_previous_values()
    {
        _store.Host["Demo.Level"] = "Debug";
        await ApplyAsync();

        _store.Host["Demo.Level"] = "Information";
        _store.Host["Demo.Days"] = "10";
        await ApplyAsync();

        Assert.Equal(("Debug", 90), (Options.Level, Options.Days));
    }

    // 校验失败整组回落时记固定事件号的 Error，可以接告警
    [Fact]
    public async Task A_rejected_set_is_logged_with_its_event_id()
    {
        _store.Host["Demo.Days"] = "10";

        await ApplyAsync();

        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, Assert.Single(Logged(SettingLogEvents.HostSettingsRejected)).Level);
    }

    // 一项解不开只影响该项：它沿用当前生效的值，其余照常应用；解密失败在解密点记一次事件
    [Fact]
    public async Task A_secret_that_cannot_be_decrypted_keeps_its_current_value_and_the_others_apply()
    {
        _store.Host["Demo.Password"] = Protect(_dataProtection, "Demo.Password", "p1");
        await ApplyAsync();
        Assert.Equal("p1", Options.Password);

        _store.Host["Demo.Password"] = Protect(new EphemeralDataProtectionProvider(), "Demo.Password", "p2");
        _store.Host["Demo.Level"] = "Debug";
        await ApplyAsync();

        Assert.Equal(("p1", "Debug"), (Options.Password, Options.Level));
        var logged = Assert.Single(Logged(SettingLogEvents.DecryptionFailed));
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, logged.Level);
        Assert.Contains("Demo.Password", logged.Message);
    }

    // 从未生效过的机密解不开时回落到部署配置，不阻止其他项
    [Fact]
    public async Task A_secret_never_applied_falls_back_to_the_deployment_configuration()
    {
        _store.Host["Demo.Password"] = Protect(new EphemeralDataProtectionProvider(), "Demo.Password", "p2");
        _store.Host["Demo.Level"] = "Debug";

        await ApplyAsync();

        Assert.Equal(("from-config", "Debug"), (Options.Password, Options.Level));
    }

    [Fact]
    public async Task A_committed_host_write_is_applied_to_this_process()
    {
        _store.Host["Demo.Level"] = "Debug";

        await HandleAsync(new SettingChangedEvent("Demo.Level", SettingScopes.Host, null));

        Assert.Equal("Debug", Options.Level);
    }

    [Fact]
    public async Task Writes_to_unbound_or_non_host_settings_are_ignored()
    {
        _store.Host["Demo.Level"] = "Debug";

        await HandleAsync(new SettingChangedEvent("Demo.Unbound", SettingScopes.Host, null));
        await HandleAsync(new SettingChangedEvent("Demo.Level", SettingScopes.Tenant, null));

        Assert.Equal("warning", Options.Level);
    }

    // 租户上下文读不到宿主行，"读不到"不能当成"都没设"推进配置
    [Fact]
    public async Task Nothing_is_applied_when_the_host_scope_is_unreachable()
    {
        _store.Host["Demo.Level"] = "Debug";
        await ApplyAsync();
        _store.CanAccessHostScope = false;
        _store.Host.Clear();

        await ApplyAsync();

        Assert.Equal("Debug", Options.Level);
    }

    // 最早的请求与日志要用设置里的值：首次应用必须在宿主开始接收请求之前完成，而不是在后台慢慢跑
    [Fact]
    public async Task Stored_values_are_applied_before_the_host_has_started()
    {
        _store.Host["Demo.Level"] = "Debug";

        await _host.StartAsync();
        try
        {
            Assert.Equal("Debug", Options.Level);
        }
        finally
        {
            await _host.StopAsync();
        }
    }

    // 正确性不能靠登记顺序：先于 AddHostSettings 登记的托管服务在自己的 StartAsync 里读到的也是设置值
    [Fact]
    public async Task A_hosted_service_registered_earlier_reads_stored_values_when_it_starts()
    {
        _store.Host["Demo.Level"] = "Debug";
        var early = new LevelProbe();
        using var host = Build(attach: true, configureFirst: services => services.AddHostedService(provider =>
        {
            early.Monitor = provider.GetRequiredService<IOptionsMonitor<DemoOptions>>();
            return early;
        }));

        await host.StartAsync();
        await host.StopAsync();

        Assert.Equal("Debug", early.LevelAtStart);
    }

    // 启动时读不到库不阻断启动，但就绪检查挡住流量；之后某次应用成功即恢复
    [Fact]
    public async Task A_failed_startup_apply_is_unready_until_a_later_apply_succeeds()
    {
        _store.FailingHostReads = 1;

        await _host.StartAsync();
        try
        {
            Assert.Equal(HealthStatus.Unhealthy, await ReadinessAsync());

            await ApplyAsync();

            Assert.Equal(HealthStatus.Healthy, await ReadinessAsync());
        }
        finally
        {
            await _host.StopAsync();
        }
    }

    // 库里没有任何宿主设置也是一次成功应用：部署配置就是预期的值
    [Fact]
    public async Task An_empty_store_is_ready_after_startup()
    {
        await _host.StartAsync();
        await _host.StopAsync();

        Assert.Equal(HealthStatus.Healthy, await ReadinessAsync());
    }

    // 首次一组被拒时仍在用部署配置：同组重试仍未就绪，修正后才就绪；已就绪后新组被拒不退回未就绪
    [Fact]
    public async Task A_rejected_first_set_stays_unready_until_a_valid_set_is_accepted()
    {
        _store.Host["Demo.Days"] = "10";
        await ApplyAsync();
        await ApplyAsync();
        Assert.Equal(HealthStatus.Unhealthy, await ReadinessAsync());

        _store.Host["Demo.Days"] = "60";
        await ApplyAsync();
        Assert.Equal(HealthStatus.Healthy, await ReadinessAsync());

        _store.Host["Demo.Days"] = "10";
        await ApplyAsync();
        Assert.Equal(HealthStatus.Healthy, await ReadinessAsync());
    }

    // 绑定抛异常（值转换不成属性类型）时换回上一组：同值重试不能因为"与当前组相同"就被当成已生效
    [Fact]
    public async Task A_set_that_fails_to_bind_stays_unready_on_retry()
    {
        _store.Host["Demo.Days"] = "not-a-number";
        await Assert.ThrowsAnyAsync<Exception>(ApplyAsync);
        await Assert.ThrowsAnyAsync<Exception>(ApplyAsync);
        Assert.Equal((HealthStatus.Unhealthy, 90), (await ReadinessAsync(), Options.Days));

        _store.Host["Demo.Days"] = "60";
        await ApplyAsync();
        Assert.Equal(HealthStatus.Healthy, await ReadinessAsync());
    }

    // 一次性宿主（迁移程序）不调用 StartAsync：经公开入口立即推进，之后首次读取的选项即是设置值
    [Fact]
    public async Task A_one_shot_host_applies_stored_values_without_starting()
    {
        _store.Host["Demo.Level"] = "Debug";

        await _host.ApplyHostSettingsAsync();

        Assert.Equal("Debug", _host.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Level);
    }

    [Fact]
    public async Task Applying_without_attaching_the_configuration_source_fails()
    {
        using var host = Build(attach: false);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.ApplyHostSettingsAsync());

        Assert.Contains("UseHostSettings()", error.Message);
    }

    [Fact]
    public void Refresh_runs_on_every_instance()
    {
        var job = Assert.Single(_host.Services.GetServices<RecurringJobDefinition>());

        Assert.Equal((HostSettingRefreshJob.Name, RecurringJobScope.EveryInstance), (job.Name, job.Scope));
    }

    [Fact]
    public async Task Starting_without_attaching_the_configuration_source_fails()
    {
        using var host = Build(attach: false);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());

        Assert.Contains("UseHostSettings()", error.Message);
    }

    [Fact]
    public void Binding_a_setting_that_is_not_process_wide_fails()
    {
        using var host = Build(attach: true, extraBinding: "Demo.Layered");

        var error = Assert.Throws<InvalidOperationException>(
            () => host.Services.GetRequiredService<ISettingDefinitionManager>().GetAll());

        Assert.Contains("not host-scoped", error.Message);
    }

    // 机密设置按读取器的用途链加密；换一个密钥环加密的密文本进程解不开
    private static string Protect(IDataProtectionProvider provider, string name, string value)
        => provider.CreateProtector("Leistd.Settings.EncryptedValue.v1").CreateProtector(name).Protect(value);

    private IReadOnlyList<FakeLogRecord> Logged(int eventId)
        => [.. _host.Services.GetFakeLogCollector().GetSnapshot().Where(record => record.Id.Id == eventId)];

    private async Task<HealthStatus> ReadinessAsync()
        => (await _host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync()).Entries["host-settings"].Status;

    private DemoOptions Options => _host.Services.GetRequiredService<IOptionsMonitor<DemoOptions>>().CurrentValue;

    private async Task ApplyAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<HostSettingApplier>().ApplyAsync();
    }

    private async Task HandleAsync(SettingChangedEvent @event)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IEventHandler<SettingChangedEvent>>().HandleAsync(@event);
    }

    private IHost Build(
        bool attach,
        string? extraBinding = null,
        bool readOnlyLevel = false,
        Action<IServiceCollection>? configureFirst = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        configureFirst?.Invoke(builder.Services);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Demo:Level"] = "warning",
            ["Demo:Enabled"] = "True",
            ["Demo:Days"] = "90",
            ["Demo:Password"] = "from-config",
        });

        builder.Services
            .AddSettingsCore()
            .AddSingleton<ISettingStore>(_store)
            .AddMemoryLocalLock()
            .AddSingleton<IUnitOfWorkManager>(new RecordingUnitOfWorkManager())
            .AddSingleton<ICurrentUser>(new FakeCurrentUser())
            .AddSingleton<ISettingDefinitionProvider, Definitions>()
            .AddSingleton<IDataProtectionProvider>(_dataProtection)
            .AddFakeLogging()
            .AddHostSettings(bindings =>
            {
                bindings
                    .BindOption<DemoOptions>("Demo.Level", "Demo", nameof(DemoOptions.Level))
                    .BindOption<DemoOptions>("Demo.Enabled", "Demo", nameof(DemoOptions.Enabled))
                    .BindOption<DemoOptions>("Demo.Days", "Demo", nameof(DemoOptions.Days))
                    .BindOption<DemoOptions>("Demo.Password", "Demo", nameof(DemoOptions.Password))
                    .Bind("Demo.Missing", ["Demo:Missing"], fallback: "fallback");
                if (extraBinding is not null)
                {
                    bindings.Bind(extraBinding, ["Demo:Layered"]);
                }
            });
        if (readOnlyLevel)
        {
            builder.Services.AddSingleton<ISettingDefinitionProvider, ReadOnlyLevel>();
        }

        builder.Services.AddHealthChecks().AddHostSettings(tags: ["ready"]);
        builder.Services.AddOptions<DemoOptions>()
            .BindConfiguration("Demo")
            .Validate(options => options.Days >= 30, "Days must be at least 30.");

        var host = builder.Build();
        return attach ? host.UseHostSettings() : host;
    }

    private sealed class DemoOptions
    {
        public string Level { get; set; } = "Information";

        public bool Enabled { get; set; }

        public int Days { get; set; } = 365;

        public string? Password { get; set; }
    }

    private sealed class LevelProbe : IHostedService
    {
        public IOptionsMonitor<DemoOptions>? Monitor { get; set; }

        public string? LevelAtStart { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            LevelAtStart = Monitor!.CurrentValue.Level;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class ReadOnlyLevel : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context)
        {
        }

        public void PostDefine(ISettingDefinitionContext context) => context.GetOrNull("Demo.Level")!.AsReadOnly();
    }

    private sealed class Definitions : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context)
        {
            context.Add("Demo.Level", scopes: SettingScopes.Host).WithAllowedValues("Debug", "Information", "Warning");
            context.Add("Demo.Enabled", scopes: SettingScopes.Host).AsBoolean();
            context.Add("Demo.Days", scopes: SettingScopes.Host).AsInteger(30, 3650);
            context.Add("Demo.Password", scopes: SettingScopes.Host).IsEncrypted = true;
            context.Add("Demo.Missing", scopes: SettingScopes.Host);
            context.Add("Demo.Unbound", scopes: SettingScopes.Host);
            context.Add("Demo.Layered", scopes: SettingScopes.Tenant);
        }
    }
}
