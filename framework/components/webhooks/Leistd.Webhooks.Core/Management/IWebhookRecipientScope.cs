namespace Leistd.Webhooks.Management;

/// <summary>当前调用获授权管理的 webhook 接收方，由宿主在服务作用域内提供。</summary>
public interface IWebhookRecipientScope
{
    internal const int MaxRecipientLength = 128;

    /// <summary>接收方的不透明标识，最长 128 字符；<see langword="null"/> 表示平台范围。</summary>
    /// <remarks>宿主应从已授权的身份或业务上下文解析标识，并在同一次操作中保持一致。</remarks>
    string? Recipient { get; }
}

internal sealed class DefaultWebhookRecipientScope : IWebhookRecipientScope
{
    public string? Recipient => null;
}
