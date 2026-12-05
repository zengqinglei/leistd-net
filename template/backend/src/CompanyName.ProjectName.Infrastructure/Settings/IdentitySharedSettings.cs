#if (RemoteTokenAuth)
namespace CompanyName.ProjectName.Infrastructure.Settings;

/// <summary>Identity 共享给本服务只读的设置：提供方名与设置名，设置名与 Identity 的定义一致。</summary>
/// <remarks>Identity 经 <c>/api/v1/internal/shared-settings/{tenant}</c> 提供；本服务不定义这些设置，也不能写。</remarks>
public static class IdentitySharedSettings
{
    /// <summary>提供方名：读取时传给 <c>ISharedSettingReader</c>，也是命名客户端名。</summary>
    public const string Provider = "IdentitySharedSettings";

    /// <summary>敏感操作二次验证：管理他人的敏感操作是否要求近期验证。</summary>
    public const string RecentVerificationEnabled = "Security.RecentVerification.Enabled";

    /// <summary>敏感操作二次验证的有效期（分钟）。</summary>
    public const string RecentVerificationWindowMinutes = "Security.RecentVerification.WindowMinutes";

    /// <summary>有效期的默认值（分钟）：读不到、或读到的值不在 Identity 的值域（1–60）内时使用。</summary>
    public const int DefaultRecentVerificationWindowMinutes = 5;
}
#endif
