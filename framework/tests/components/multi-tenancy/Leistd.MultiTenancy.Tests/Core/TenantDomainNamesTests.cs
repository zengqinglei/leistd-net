using Leistd.MultiTenancy.Stores;
using Xunit;

namespace Leistd.MultiTenancy.Tests.Core;

/// <summary>租户域名的规范化：管理写入、主机名解析与邮箱域名发现都取这一个值，写入与查询才对得上。</summary>
public sealed class TenantDomainNamesTests
{
    /// <summary>大小写、首尾空白、尾点不敏感；国际化域名按浏览器实际发送的 punycode 存。</summary>
    [Theory]
    [InlineData("Portal.A.Test", "portal.a.test")]
    [InlineData("  portal.a.test.  ", "portal.a.test")]
    [InlineData("例子.测试", "xn--fsqu00a.xn--0zwm56d")]
    [InlineData("a-1.b2.example.com", "a-1.b2.example.com")]
    public void Equivalent_spellings_normalize_to_one_value(string input, string expected)
        => Assert.Equal(expected, TenantDomainNames.Normalize(input));

    /// <summary>站点域名只能是主机名：端口、路径、协议、通配符、IP、单段名与超长值都无效。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("portal.a.test:8443")]
    [InlineData("portal.a.test/login")]
    [InlineData("https://portal.a.test")]
    [InlineData("*.a.test")]
    [InlineData("192.168.1.10")]
    [InlineData("[::1]")]
    [InlineData("-portal.a.test")]
    [InlineData("portal..a.test")]
    [InlineData("portal.a.test..")]
    [InlineData("alice@corp.test")]
    [InlineData("por tal.a.test")]
    public void Non_host_values_are_rejected(string? input)
        => Assert.Null(TenantDomainNames.Normalize(input));

    [Fact]
    public void Labels_and_total_length_follow_dns_limits()
    {
        Assert.Null(TenantDomainNames.Normalize(new string('a', 64) + ".test"));
        Assert.NotNull(TenantDomainNames.Normalize(new string('a', 63) + ".test"));

        var tooLong = string.Join('.', Enumerable.Repeat(new string('a', 63), 4));
        Assert.Equal(255, tooLong.Length);
        Assert.Null(TenantDomainNames.Normalize(tooLong));
    }
}
