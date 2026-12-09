using Leistd.ExceptionHandling;
using Leistd.MultiTenancy.Errors;

namespace Leistd.MultiTenancy.Exceptions;

/// <summary>表示站点域名已被其他租户登记。</summary>
public class DuplicateTenantSiteHostException : BusinessException
{
    /// <summary>构造异常。</summary>
    /// <param name="host">冲突的规范化站点域名。</param>
    public DuplicateTenantSiteHostException(string host)
        : base(MultiTenancyErrorCodes.SiteHostTaken, $"Site host is already registered by another tenant: {host}")
    {
        Host = host;
        WithData("Host", host);
    }

    /// <summary>冲突的规范化站点域名。</summary>
    public string Host { get; }
}
