using System.Globalization;
using System.Net;

namespace Leistd.MultiTenancy.Stores;

/// <summary>租户域名（站点域名与登录邮箱域名）的规范化规则。</summary>
/// <remarks>管理写入、按主机名解析与邮箱域名发现都经 <see cref="Normalize"/> 取同一个值，存储按规范化值精确匹配。</remarks>
public static class TenantDomainNames
{
    /// <summary>规范化域名的最大长度。</summary>
    public const int MaxLength = 253;

    /// <summary>每个租户每种域名最多登记的条数。</summary>
    public const int MaxCountPerKind = 20;

    private const int MaxLabelLength = 63;

    private static readonly IdnMapping Idn = new();

    /// <summary>规范化为浏览器实际发送的 ASCII 小写主机名；不是合法域名时返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 去首尾空白与一个尾点，国际化域名转 punycode，再转小写。合法域名至少两段，每段只含字母、数字与连字符、
    /// 不以连字符首尾、不超过 63 个字符，总长不超过 <see cref="MaxLength"/>；带端口、路径、通配符或是 IP 地址的一律无效。
    /// </remarks>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var host = value.Trim();
        if (host.EndsWith('.'))
        {
            host = host[..^1];
        }

        try
        {
            host = Idn.GetAscii(host).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (host.Length > MaxLength)
        {
            return null;
        }

        var labels = host.Split('.');
        if (labels.Length < 2 || labels.Any(label => LabelFailure(label) is not null))
        {
            return null;
        }

        // 全数字段的 IPv4 能通过标签规则，单独排除
        return IPAddress.TryParse(host, out _) ? null : host;
    }

    // 单个 DNS 标签的规则；合法返回 null，否则返回面向运维的英文原因（DomainFormat 启动校验共用）
    internal static string? LabelFailure(string label)
    {
        if (label.Length is 0 or > MaxLabelLength)
        {
            return $"label '{label}' is empty or exceeds {MaxLabelLength} characters.";
        }

        if (!char.IsAsciiLetterOrDigit(label[0]) || !char.IsAsciiLetterOrDigit(label[^1]))
        {
            return $"label '{label}' must start and end with a letter or digit.";
        }

        return label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')
            ? $"label '{label}' may contain only letters, digits and hyphens."
            : null;
    }
}
