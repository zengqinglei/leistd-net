namespace Leistd.Notifications.Teams.Options;

/// <summary>Teams 通知渠道的选项；只供 <c>TeamsNotificationChannel</c> 使用，发送客户端的凭据由调用方传入。</summary>
public sealed class TeamsNotificationOptions
{
    /// <summary>默认配置节。</summary>
    public const string SectionName = "Leistd:Notifications:Teams";

    /// <summary>机器人的应用（客户端）ID，与 <see cref="AppSecret"/>、<see cref="TenantId"/> 同时配置。</summary>
    /// <remarks>可以不配：不配时不投个人，外部群只能用 Webhook 地址，发到会话编号会失败。</remarks>
    public string? AppId { get; set; }

    /// <summary>机器人的客户端密钥。</summary>
    public string? AppSecret { get; set; }

    /// <summary>机器人所属的 Microsoft Entra 租户 ID。</summary>
    public string? TenantId { get; set; }

    /// <summary>站点对外地址，用于把站内链接转成按钮能打开的绝对地址；配置时须是绝对 http(s) 地址。</summary>
    /// <remarks>可以不配：不配时站内链接不出按钮，绝对 http(s) 链接照常。</remarks>
    public string? PublicBaseUrl { get; set; }

    /// <summary>按钮文字；不配时为 <c>View details</c>。</summary>
    public string? LinkText { get; set; }
}
