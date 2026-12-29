using Leistd.Settings.Resolution;

namespace Leistd.Settings.Definitions;

/// <summary>一项设置的定义。</summary>
public interface ISettingDefinition
{
    /// <summary>设置名称（全局唯一）。</summary>
    string Name { get; }

    /// <summary>显示名称。</summary>
    /// <remarks>框架原样返回，作为宿主词条缺失时的回落文案（见 <c>SettingManagementOptions.LocalizationResource</c>）。</remarks>
    string? DisplayName { get; set; }

    /// <summary>代码默认值；任何层级都没有值时返回它。</summary>
    string? DefaultValue { get; set; }

    /// <summary>允许覆盖该设置的层级。</summary>
    SettingScopes Scopes { get; }

    /// <summary>所属分组的稳定标识；<see langword="null"/> 表示未分组。</summary>
    /// <remarks>只承载分组标识，展示文案由宿主按标识查词条表。</remarks>
    string? Group { get; set; }

    /// <summary>是否允许下发到客户端，默认 <see langword="false"/>。</summary>
    bool IsVisibleToClients { get; set; }

    /// <summary>是否共享给其他服务只读，默认 <see langword="false"/>。</summary>
    /// <remarks>
    /// <para>共享设置经 <c>MapSharedSettings</c> 映射的端点按租户下发生效值（租户层的值，没有时为代码默认值），
    /// 不含个人覆盖；进程级（<see cref="SettingScopes.Host"/>）设置只随宿主那一份下发，不出现在租户的响应里。
    /// 其他服务用 <c>Leistd.Settings.ServiceClient</c> 的读取器读取。</para>
    /// <para>只有非机密、允许租户层或进程级的设置可以共享，否则首次访问定义时抛出 <see cref="InvalidOperationException"/>。</para>
    /// </remarks>
    bool IsShared { get; set; }

    /// <summary>是否为机密设置：值落库前加密，读取时解密。</summary>
    /// <remarks>
    /// <para>用于口令、令牌一类的值。加解密默认用宿主的 Data Protection（<c>IDataProtectionProvider</c>），
    /// 可经 <see cref="Options.SettingEncryptionOptions"/> 换成专用实例；都没有时，读写机密设置会失败，不会存成明文。</para>
    /// <para>机密设置永不下发客户端：即使标记了 <see cref="IsVisibleToClients"/>，
    /// <see cref="ISettingProvider.GetAllAsync"/> 按“仅客户端可见”读取时也不包含它；该标记只表示界面上可写。</para>
    /// <para>代码默认值不加密：机密设置的默认值应当为空，由宿主在未设置时自行回落（例如回落到配置文件）。</para>
    /// </remarks>
    bool IsEncrypted { get; set; }

    /// <summary>设置页是否下发机密值的尾 4 位，默认 <see langword="false"/>；何时为空见 <see cref="Dtos.SettingOutputDto.SecretSuffix"/>。</summary>
    /// <remarks>
    /// <para>用于机器生成的高熵密钥（如 OAuth client secret），管理员据此核对配的是哪一把；人设口令不要开启，尾 4 位会缩小猜测空间。
    /// 只能用于 <see cref="IsEncrypted"/> 且不允许用户层的设置，否则首次访问定义时抛出 <see cref="InvalidOperationException"/>。</para>
    /// <para>接口默认实现恒为 <see langword="false"/>，赋值抛出 <see cref="NotSupportedException"/>；
    /// <see cref="ISettingDefinitionContext.Add"/> 返回的定义支持赋值。</para>
    /// </remarks>
    bool IsSecretSuffixVisible
    {
        get => false;
        set => throw new NotSupportedException($"Setting '{Name}' does not support exposing a secret suffix.");
    }

    /// <summary>是否为只读设置，默认 <see langword="false"/>：任何层级都不能写入或清除，生效值恒为 <see cref="DefaultValue"/>。</summary>
    /// <remarks>
    /// <para>用于由代码固定、只展示给用户的设置（如系统必达的通知）。写入与清除抛出错误码 <c>Setting:ReadOnly</c> 的业务异常，
    /// 先于层级与取值校验；读取器与共享端点忽略库中留存的旧覆盖值。</para>
    /// <para>只读设置不能是机密设置，默认值不能为空，否则首次访问定义时抛出 <see cref="InvalidOperationException"/>。</para>
    /// <para>接口默认实现恒为 <see langword="false"/>，赋值抛出 <see cref="NotSupportedException"/>；
    /// <see cref="ISettingDefinitionContext.Add"/> 返回的定义支持赋值。</para>
    /// </remarks>
    bool IsReadOnly
    {
        get => false;
        set => throw new NotSupportedException($"Setting '{Name}' does not support being read-only.");
    }

    /// <summary>值的类型，写入时据此校验。</summary>
    /// <remarks>默认 <see cref="SettingValueType.Text"/>；界面也据此渲染控件。</remarks>
    SettingValueType ValueType { get; set; }

    /// <summary>整数设置的下界（含）；<see langword="null"/> 表示不限。</summary>
    int? Minimum { get; set; }

    /// <summary>整数设置的上界（含）；<see langword="null"/> 表示不限。</summary>
    int? Maximum { get; set; }

    /// <summary>允许的取值（按序号比较）；<see langword="null"/> 表示不限。</summary>
    /// <remarks>写入端据此拒绝候选之外的值，界面据此渲染下拉框。</remarks>
    IReadOnlyList<string>? AllowedValues { get; set; }
}
