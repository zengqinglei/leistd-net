namespace Leistd.Settings.Definitions;

/// <summary>首次访问时汇总全部 <see cref="ISettingDefinitionProvider"/> 的定义。</summary>
/// <remarks>定义在进程生命周期内不变，一次性构建后只读；名称冲突在构建时抛出。</remarks>
/// <param name="providers">已注册的定义提供者。</param>
public sealed class SettingDefinitionManager(IEnumerable<ISettingDefinitionProvider> providers) : ISettingDefinitionManager
{
    private readonly Lazy<SettingDefinitionContext> _context = new(() =>
    {
        var context = new SettingDefinitionContext();
        var all = providers.ToList();
        foreach (var provider in all)
        {
            provider.Define(context);
        }

        foreach (var provider in all)
        {
            provider.PostDefine(context);
        }

        ValidateShared(context.GetAll());
        ValidateSecretSuffix(context.GetAll());
        ValidateReadOnly(context.GetAll());
        return context;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    // 共享端点按租户下发明文生效值：机密值不能离开本服务，进程级设置没有租户维度，只有用户层的设置没有租户值
    private static void ValidateShared(IReadOnlyList<ISettingDefinition> definitions)
    {
        var invalid = definitions
            .Where(definition => definition.IsShared)
            .Select(definition => definition.IsEncrypted ? $"'{definition.Name}' is encrypted"
                : definition.Scopes.HasFlag(SettingScopes.Host) ? $"'{definition.Name}' is a host-scope setting"
                : !definition.Scopes.HasFlag(SettingScopes.Tenant) ? $"'{definition.Name}' does not allow the tenant scope"
                : null)
            .OfType<string>()
            .ToList();
        if (invalid.Count > 0)
        {
            throw new InvalidOperationException(
                "Only non-encrypted settings that allow the tenant scope can be shared with other services: "
                + string.Join("; ", invalid) + ".");
        }
    }

    // 尾号从解密后的明文截取，只对机密设置有意义（非机密设置的值本就整值下发）；
    // 允许用户层的定义会让个人页与系统页各有一层，尾号取不准是哪一层，也会把组织层的尾号发给只能改个人值的人
    private static void ValidateSecretSuffix(IReadOnlyList<ISettingDefinition> definitions)
    {
        var invalid = definitions
            .Where(definition => definition.IsSecretSuffixVisible)
            .Select(definition => !definition.IsEncrypted ? $"'{definition.Name}' is not encrypted"
                : definition.Scopes.HasFlag(SettingScopes.User) ? $"'{definition.Name}' allows the user scope"
                : null)
            .OfType<string>()
            .ToList();
        if (invalid.Count > 0)
        {
            throw new InvalidOperationException(
                "A secret suffix requires an encrypted setting without the user scope: " + string.Join(", ", invalid) + ".");
        }
    }

    // 只读设置的生效值恒为代码默认值：默认值为空就没有可展示的值，机密默认值又不加密、也不下发
    private static void ValidateReadOnly(IReadOnlyList<ISettingDefinition> definitions)
    {
        var invalid = definitions
            .Where(definition => definition.IsReadOnly)
            .Select(definition => definition.IsEncrypted ? $"'{definition.Name}' is encrypted"
                : string.IsNullOrEmpty(definition.DefaultValue) ? $"'{definition.Name}' has no default value"
                : null)
            .OfType<string>()
            .ToList();
        if (invalid.Count > 0)
        {
            throw new InvalidOperationException(
                "A read-only setting requires a non-encrypted definition with a default value: " + string.Join(", ", invalid) + ".");
        }
    }

    /// <inheritdoc />
    public ISettingDefinition? GetOrNull(string name) => _context.Value.GetOrNull(name);

    /// <inheritdoc />
    public IReadOnlyList<ISettingDefinition> GetAll() => _context.Value.GetAll();
}
