namespace Leistd.MultiTenancy.Stores;

/// <summary>租户登记的域名种类。</summary>
/// <remarks>数值落库，不得改动。</remarks>
public enum TenantDomainKind
{
    /// <summary>站点域名：请求主机名等于它时直接确定租户，全平台唯一。</summary>
    SiteHost = 1,

    /// <summary>登录邮箱域名：登录页按邮箱域名段推荐租户，可被多个租户共用。</summary>
    LoginEmailDomain = 2
}
