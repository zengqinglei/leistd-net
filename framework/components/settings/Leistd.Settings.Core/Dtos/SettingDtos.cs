namespace Leistd.Settings.Dtos;

/// <summary>一项设置在各层级上的覆盖值、可写层级与值元数据。</summary>
/// <remarks>
/// 给的是各层级的原始覆盖值而不是回落后的生效值，供设置页分层编辑；<see langword="null"/> 表示该层未覆盖。
/// 层级用布尔量表达，不受宿主枚举序列化方式影响。
/// </remarks>
/// <param name="Name">设置名称。</param>
/// <param name="DisplayName">已按请求 culture 翻译的显示名称。</param>
/// <param name="Group">所属分组的稳定标识；未分组的归入默认分组。</param>
/// <param name="GroupDisplayName">已按请求 culture 翻译的分组名称。</param>
/// <param name="UserValue">当前用户的个人覆盖值；<see langword="null"/> 表示未覆盖。</param>
/// <param name="TenantValue">当前租户（宿主上下文下为宿主）的覆盖值；进程级设置的值也在这里。</param>
/// <param name="DefaultValue">代码默认值。</param>
/// <param name="AllowsTenantScope">是否允许写入租户级默认值。</param>
/// <param name="AllowsUserScope">是否允许用户覆盖为个人偏好。</param>
/// <param name="AllowsHostScope">是否是进程级设置；为 <see langword="true"/> 时另两个层级标记都是 <see langword="false"/>。</param>
/// <param name="Minimum">整数设置的下界；其它为 <see langword="null"/>。</param>
/// <param name="Maximum">整数设置的上界；其它为 <see langword="null"/>。</param>
/// <param name="IsBoolean">布尔设置：值只能是 <c>true</c> / <c>false</c>。</param>
/// <param name="IsSecret">机密设置：各层的值与默认值一律不下发，界面渲染成只写的输入框。</param>
/// <param name="HasSecretValue">机密设置在可写的那一层是否已经设过值；非机密设置恒为 <see langword="false"/>。</param>
/// <param name="AllowedValues">候选值；不限时为 <see langword="null"/>。</param>
/// <param name="CanManage">调用方能否写入租户层（宿主上下文下为进程级）的值，由 HTTP 端点按授权策略计算；
/// 直接调用 <see cref="Management.ISettingManagementService"/> 时恒为 <see langword="false"/>。</param>
public record SettingOutputDto(
    string Name,
    string DisplayName,
    string Group,
    string GroupDisplayName,
    string? UserValue,
    string? TenantValue,
    string? DefaultValue,
    bool AllowsTenantScope,
    bool AllowsUserScope,
    bool AllowsHostScope,
    int? Minimum = null,
    int? Maximum = null,
    bool IsBoolean = false,
    bool IsSecret = false,
    bool HasSecretValue = false,
    IReadOnlyList<string>? AllowedValues = null,
    bool CanManage = false)
{
    /// <summary>机密值解密后的尾 4 位，取租户层（宿主上下文下为进程级）的值。</summary>
    /// <remarks>定义未开启 <see cref="Definitions.ISettingDefinition.IsSecretSuffixVisible"/>、该层没有值、明文不足 12 个字符或解不开时为
    /// <see langword="null"/>。放在记录体内而不是主构造参数，保留原有构造与解构签名。</remarks>
    public string? SecretSuffix { get; init; }

    /// <summary>只读设置（<see cref="Definitions.ISettingDefinition.IsReadOnly"/>）：任何层级都不可写，生效值恒为 <see cref="DefaultValue"/>，
    /// 此时 <see cref="UserValue"/> 与 <see cref="TenantValue"/> 恒为 <see langword="null"/>。</summary>
    /// <remarks>层级标记与 <see cref="CanManage"/> 照旧决定该项显示在哪一页、谁能看到；只读只表示不可写，也没有恢复默认等附属动作。</remarks>
    public bool IsReadOnly { get; init; }
}

/// <summary>写入一项设置。</summary>
/// <param name="Name">设置名称。</param>
/// <param name="Value">设置值；<see langword="null"/> 表示清除该层级的值，回落到下一层。</param>
public record SetSettingInputDto(string Name, string? Value);

/// <summary>一个租户的共享设置生效值，由 <c>MapSharedSettings</c> 映射的端点返回。</summary>
/// <remarks>
/// 只含标记了 <see cref="Definitions.ISettingDefinition.IsShared"/> 的设置；值为租户层的值，没有时为代码默认值，可以是 <see langword="null"/>。
/// 进程级设置只在 <see cref="HostSegment"/> 的响应里。
/// 两端都按 <c>JsonSerializerDefaults.Web</c> 序列化，不随宿主的 JSON 配置变化。
/// </remarks>
/// <param name="Values">设置名 → 生效值。</param>
public record SharedSettingsDto(IReadOnlyDictionary<string, string?> Values)
{
    /// <summary>端点路径里租户段的宿主取值；其他取值为租户 Id。</summary>
    public const string HostSegment = "host";
}
