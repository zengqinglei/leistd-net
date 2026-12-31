namespace Leistd.Notifications.Teams.Messages;

/// <summary>Teams 单租户机器人的凭据。</summary>
/// <param name="AppId">机器人的应用（客户端）ID。</param>
/// <param name="AppSecret">客户端密钥。</param>
/// <param name="TenantId">机器人所属的 Microsoft Entra 租户 ID。</param>
public sealed record TeamsBotCredentials(string AppId, string AppSecret, string TenantId)
{
    /// <summary>只含应用与租户 ID，不输出密钥。</summary>
    public override string ToString()
        => $"{nameof(TeamsBotCredentials)} {{ {nameof(AppId)} = {AppId}, {nameof(TenantId)} = {TenantId} }}";
}
