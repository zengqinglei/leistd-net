namespace Leistd.Notifications.Lark.Messages;

/// <summary>Lark 企业自建应用的凭据，应用须已启用机器人。</summary>
/// <param name="AppId">应用 ID。</param>
/// <param name="AppSecret">应用密钥。</param>
public sealed record LarkAppCredentials(string AppId, string AppSecret)
{
    /// <summary>只含应用 ID，不输出密钥。</summary>
    public override string ToString() => $"{nameof(LarkAppCredentials)} {{ {nameof(AppId)} = {AppId} }}";
}
