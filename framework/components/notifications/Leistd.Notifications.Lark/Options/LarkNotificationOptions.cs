namespace Leistd.Notifications.Lark.Options;

/// <summary>Lark 通知渠道的选项；只供 <c>LarkNotificationChannel</c> 使用，发送客户端的凭据由调用方传入。</summary>
public sealed class LarkNotificationOptions
{
    /// <summary>默认配置节。</summary>
    public const string SectionName = "Leistd:Notifications:Lark";

    /// <summary>应用 ID，与 <see cref="AppSecret"/> 同时配置。</summary>
    /// <remarks>可以不配：不配时不投个人，外部群只能用 Webhook 地址，发到群编号会失败。</remarks>
    public string? AppId { get; set; }

    /// <summary>应用密钥。</summary>
    public string? AppSecret { get; set; }

    /// <summary>群自定义机器人的签名密钥，本渠道的全部 Webhook 共用；没有启用签名校验时不配。</summary>
    public string? WebhookSigningSecret { get; set; }

    /// <summary>站点对外地址，用于把站内链接转成按钮能打开的绝对地址；配置时须是绝对 http(s) 地址。</summary>
    /// <remarks>可以不配：不配时站内链接不出按钮，绝对 http(s) 链接照常。</remarks>
    public string? PublicBaseUrl { get; set; }

    /// <summary>按钮文字；不配时为 <c>View details</c>。</summary>
    public string? LinkText { get; set; }
}
