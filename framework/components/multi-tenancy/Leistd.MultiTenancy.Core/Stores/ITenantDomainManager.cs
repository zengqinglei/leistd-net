using Leistd.MultiTenancy.Exceptions;

namespace Leistd.MultiTenancy.Stores;

/// <summary>维护租户登记的域名。</summary>
/// <remarks>
/// 可选能力，注册方式同 <see cref="ITenantDomainStore"/>。与 <see cref="ITenantManager"/> 共用控制库上下文，
/// 管理用例在同一事务型工作单元里调用二者，任何一项失败整体回滚。
/// 删除租户时释放其域名由 <see cref="ITenantManager.DeleteAsync"/> 的实现负责（EF 实现在同一次保存中删除）。
/// </remarks>
public interface ITenantDomainManager
{
    /// <summary>用给定清单整组替换租户某一种域名；空清单即清空。</summary>
    /// <remarks>逐条经 <see cref="TenantDomainNames.Normalize"/> 规范化并去重后保存。</remarks>
    /// <exception cref="Leistd.ExceptionHandling.BusinessException">
    /// 有不合法的域名（码 <c>Tenant:SiteHostInvalid</c> 或 <c>Tenant:LoginEmailDomainInvalid</c>，占位 <c>Name</c>）。
    /// </exception>
    /// <exception cref="DuplicateTenantSiteHostException">站点域名已被其他租户登记（含并发落败）。</exception>
    Task ReplaceAsync(
        Guid tenantId,
        TenantDomainKind kind,
        IEnumerable<string> names,
        CancellationToken cancellationToken = default);
}
