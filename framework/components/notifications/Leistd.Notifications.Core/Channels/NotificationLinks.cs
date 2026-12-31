namespace Leistd.Notifications.Channels;

/// <summary>把通知里的链接转成站外也能打开的绝对地址，供邮件、聊天等外发渠道使用。</summary>
public static class NotificationLinks
{
    /// <summary>绝对 http(s) 地址原样返回；以 <c>/</c> 开头的站内链接拼在站点地址之后；其余返回 <see langword="null"/>。</summary>
    /// <remarks>站点地址去掉末尾的 <c>/</c> 后直接拼接，因此可以带路径前缀（<c>https://example.com/portal</c>）或哈希路由（<c>https://example.com/#</c>）。</remarks>
    /// <param name="link">通知的链接。</param>
    /// <param name="publicBaseUrl">站点对外地址；为空时站内链接返回 <see langword="null"/>。</param>
    public static string? Resolve(string? link, string? publicBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return null;
        }

        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            return link;
        }

        // "//host" 是协议相对的外部地址，不是站内链接
        if (!string.IsNullOrWhiteSpace(publicBaseUrl) && link.StartsWith('/') && !link.StartsWith("//", StringComparison.Ordinal))
        {
            return publicBaseUrl.TrimEnd('/') + link;
        }

        return null;
    }
}
