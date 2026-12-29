using Leistd.Settings.Definitions;
using Xunit;

namespace Leistd.Settings.Tests.Core;

public class SettingDefinitionTests
{
    [Fact]
    public void Definitions_from_all_providers_are_merged()
    {
        var manager = Build(
            new DelegateProvider(c => c.Add("Display.Language", "zh-CN", SettingScopes.All)),
            new DelegateProvider(c => c.Add("Export.MaxRowsPerFile")));

        Assert.Equal(["Display.Language", "Export.MaxRowsPerFile"], manager.GetAll().Select(d => d.Name).Order());
    }

    /// <summary>分组标识随定义原样保留，未指定则为 <see langword="null"/>。</summary>
    /// <remarks>
    /// 框架只搬运这个标识、不翻译也不给回落值：分组的展示文案要请求 culture，
    /// 而定义是一次性加载并缓存的。未分组返回 null，由宿主决定摆到哪里
    /// （模板的做法是归入"其他"，而不是让它从界面上消失）。
    /// </remarks>
    [Fact]
    public void A_group_is_carried_through_as_declared()
    {
        var manager = Build(
            new DelegateProvider(c => c.Add("Display.TimeZone", group: "Display")),
            new DelegateProvider(c => c.Add("Export.MaxRowsPerFile")));

        var definitions = manager.GetAll().ToDictionary(d => d.Name);

        Assert.Equal("Display", definitions["Display.TimeZone"].Group);
        Assert.Null(definitions["Export.MaxRowsPerFile"].Group);
    }

    /// <summary>进程级与可分层覆盖互斥：组合层级在定义阶段就被拒绝。</summary>
    /// <remarks>
    /// <c>Host | User</c> 没有一致的读取解释——要么按宿主那一行、要么按用户覆盖。
    /// 允许注册的话，写入端按"允许用户级"放行，而解析端按进程级读宿主行，
    /// 于是用户改完看得见、实际读到的是另一个值。
    /// </remarks>
    [Fact]
    public void The_host_scope_cannot_be_combined_with_other_scopes()
    {
        var manager = Build(new DelegateProvider(
            c => c.Add("Logging.MinimumLevel", "Information", SettingScopes.Host | SettingScopes.User)));

        var error = Assert.Throws<ArgumentException>(() => manager.GetAll());
        Assert.Contains("host scope is exclusive", error.Message, StringComparison.Ordinal);
    }

    /// <summary>共享端点下发明文的租户层或进程级值：机密与只有用户层的设置不能共享，首次访问定义时列出全部违规项。</summary>
    /// <remarks>标记可能在 <c>PostDefine</c> 里才加上，所以在全部定义完成之后才校验。</remarks>
    [Fact]
    public void Only_plain_tenant_or_host_settings_can_be_shared()
    {
        var manager = Build(
            new DelegateProvider(c =>
            {
                c.Add("Security.StepUp.Enabled", "true").IsShared = true;
                c.Add("Display.Language", scopes: SettingScopes.All).IsShared = true;
                c.Add("Captcha.Secret").IsEncrypted = true;
                c.Add("Logging.MinimumLevel", "Information", SettingScopes.Host).IsShared = true;
                c.Add("Display.Theme", scopes: SettingScopes.User).IsShared = true;
            }),
            new PostProvider(c => c.GetOrNull("Captcha.Secret")!.IsShared = true));

        var error = Assert.Throws<InvalidOperationException>(() => manager.GetAll());

        Assert.Contains("'Captcha.Secret' is encrypted", error.Message, StringComparison.Ordinal);
        Assert.Contains("'Display.Theme' allows neither the tenant nor the host scope", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Logging.MinimumLevel", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Security.StepUp.Enabled", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Display.Language", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tenant_settings_can_be_shared()
    {
        var manager = Build(new DelegateProvider(c =>
        {
            c.Add("Security.StepUp.Enabled", "true").IsShared = true;
            c.Add("Display.Language", scopes: SettingScopes.All).IsShared = true;
            c.Add("Export.MaxRowsPerFile");
        }));

        Assert.Equal(["Display.Language", "Security.StepUp.Enabled"],
            manager.GetAll().Where(d => d.IsShared).Select(d => d.Name).Order());
    }

    // 尾号从解密后的明文截取：非机密设置开启它没有意义；允许用户层时个人页与系统页各有一层，
    // 尾号取不准是哪一层，还会把组织层的尾号发给只能改个人值的人。两者都就地失败而不是静默忽略
    [Fact]
    public void Only_encrypted_settings_without_the_user_scope_can_expose_a_secret_suffix()
    {
        var manager = Build(new DelegateProvider(c =>
        {
            c.Add("Github.ClientId", scopes: SettingScopes.Host).WithSecretSuffix();
            c.Add("Github.ClientSecret", scopes: SettingScopes.Host).WithSecretSuffix().IsEncrypted = true;
            c.Add("Captcha.SecretKey", scopes: SettingScopes.Tenant).WithSecretSuffix().IsEncrypted = true;
            c.Add("Personal.ApiKey", scopes: SettingScopes.All).WithSecretSuffix().IsEncrypted = true;
        }));

        var error = Assert.Throws<InvalidOperationException>(() => manager.GetAll());

        Assert.Contains("'Github.ClientId' is not encrypted", error.Message, StringComparison.Ordinal);
        Assert.Contains("'Personal.ApiKey' allows the user scope", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Github.ClientSecret", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Captcha.SecretKey", error.Message, StringComparison.Ordinal);
    }

    // 只读设置的生效值恒为代码默认值：没有默认值就无值可显示，机密默认值又不加密
    [Fact]
    public void Only_plain_settings_with_a_default_can_be_read_only()
    {
        var manager = Build(new DelegateProvider(c =>
        {
            c.Add("Security.InApp", "true", SettingScopes.User).AsReadOnly();
            c.Add("Security.Empty", scopes: SettingScopes.User).AsReadOnly();
            c.Add("Security.Secret", "s", SettingScopes.Tenant).AsReadOnly().IsEncrypted = true;
        }));

        var error = Assert.Throws<InvalidOperationException>(() => manager.GetAll());

        Assert.Contains("'Security.Empty' has no default value", error.Message, StringComparison.Ordinal);
        Assert.Contains("'Security.Secret' is encrypted", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Security.InApp", error.Message, StringComparison.Ordinal);
    }

    // 重名会让后注册的那份定义静默失效，读取时表现为"默认值不对"，所以就地失败。
    // 定义是惰性汇总的，容器不会主动实例化管理器，因此这个失败发生在第一次访问定义时，
    // 而不是宿主启动时——测试也只能这样触发它。
    [Fact]
    public void A_duplicate_name_fails_when_definitions_are_first_accessed()
    {
        var manager = Build(
            new DelegateProvider(c => c.Add("Display.Language")),
            new DelegateProvider(c => c.Add("Display.Language")));

        var error = Assert.Throws<InvalidOperationException>(() => manager.GetAll());

        Assert.Contains("globally unique", error.Message);
    }

    [Fact]
    public void Undefined_names_resolve_to_null()
    {
        var manager = Build(new DelegateProvider(c => c.Add("Display.Language")));

        Assert.Null(manager.GetOrNull("Nope"));
    }

    // 提供者没有注册顺序约定：调整别人声明的定义只能放在 PostDefine，排在它前面注册也要生效
    [Fact]
    public void PostDefine_runs_after_every_provider_has_defined()
    {
        var manager = Build(
            new PostProvider(c => c.GetOrNull("Logging.MinimumLevel")!.DefaultValue = "Warning"),
            new DelegateProvider(c => c.Add("Logging.MinimumLevel", "Information", SettingScopes.Host)));

        Assert.Equal("Warning", manager.GetOrNull("Logging.MinimumLevel")!.DefaultValue);
    }

    [Fact]
    public void Value_metadata_is_declared_fluently()
    {
        var manager = Build(new DelegateProvider(c =>
        {
            c.Add("Security.RequireTwoFactor", "false").AsBoolean();
            c.Add("Security.LockoutDurationMinutes", "15").AsInteger(1, 1440);
            c.Add("Logging.MinimumLevel", "Information", SettingScopes.Host).WithAllowedValues("Debug", "Information");
        }));

        Assert.Equal(SettingValueType.Boolean, manager.GetOrNull("Security.RequireTwoFactor")!.ValueType);
        var duration = manager.GetOrNull("Security.LockoutDurationMinutes")!;
        Assert.Equal((SettingValueType.Integer, 1, 1440), (duration.ValueType, duration.Minimum!.Value, duration.Maximum!.Value));
        Assert.Equal(["Debug", "Information"], manager.GetOrNull("Logging.MinimumLevel")!.AllowedValues!);
    }

    private static ISettingDefinitionManager Build(params ISettingDefinitionProvider[] providers)
        => new SettingDefinitionManager(providers);

    private sealed class DelegateProvider(Action<ISettingDefinitionContext> define) : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context) => define(context);
    }

    private sealed class PostProvider(Action<ISettingDefinitionContext> postDefine) : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context)
        {
        }

        public void PostDefine(ISettingDefinitionContext context) => postDefine(context);
    }
}
