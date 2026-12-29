namespace Leistd.Settings.ServiceClient.Reading;

/// <summary>使用方要读取的共享设置及各自读不到时的兜底值。</summary>
public sealed class SharedSettingDeclarations
{
    private readonly Dictionary<string, SharedSettingDeclaration> _items = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, SharedSettingDeclaration> Items => _items;

    /// <summary>声明一项要按当前租户读取的共享设置。</summary>
    /// <remarks>兜底值按设置的语义选：安全策略取更严格的一侧，显示类取部署基线；框架不拿本地默认值顶替。</remarks>
    /// <param name="name">设置名，与提供方定义的一致。</param>
    /// <param name="fallback">读不到时的值。</param>
    /// <returns>本声明集，便于链式声明。</returns>
    /// <exception cref="InvalidOperationException">同一设置名重复声明。</exception>
    public SharedSettingDeclarations Add(string name, string? fallback) => Add(name, new SharedSettingDeclaration(fallback, IsHost: false));

    /// <summary>声明一项要读取的进程级共享设置：不论当前租户，都读提供方宿主那一份。</summary>
    /// <remarks>提供方把它定义为 <c>SettingScopes.Host</c>；用 <see cref="Add(string, string?)"/> 声明时，租户上下文里读不到它，只会得到兜底值。</remarks>
    /// <param name="name">设置名，与提供方定义的一致。</param>
    /// <param name="fallback">读不到时的值。</param>
    /// <returns>本声明集，便于链式声明。</returns>
    /// <exception cref="InvalidOperationException">同一设置名重复声明。</exception>
    public SharedSettingDeclarations AddHost(string name, string? fallback) => Add(name, new SharedSettingDeclaration(fallback, IsHost: true));

    private SharedSettingDeclarations Add(string name, SharedSettingDeclaration declaration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_items.TryAdd(name, declaration))
        {
            throw new InvalidOperationException($"Shared setting '{name}' is already declared for this provider.");
        }

        return this;
    }
}

// 一项声明：兜底值，以及是否只读宿主那一份
internal sealed record SharedSettingDeclaration(string? Fallback, bool IsHost);
