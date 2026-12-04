#if (OpenIddictServer)
using CompanyName.ProjectName.Api.Auth.Authorization;
using CompanyName.ProjectName.Application.Auth.AppServices;
using CompanyName.ProjectName.Application.Auth.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CompanyName.ProjectName.Api.Controllers;

/// <summary>资源服务以机器身份查询指定用户此刻有没有第二因子，用于二次验证的无因子豁免。</summary>
/// <remarks>只认机器策略；机器调用不带环境租户，租户在路径里显式给出。</remarks>
[Route("api/v1/internal/users")]
public sealed class InternalUserSecondFactorController(ISecondFactorStatusAppService secondFactorStatus) : BaseController
{
    /// <summary>读取指定作用域内用户的第二因子状态。租户不存在或已停用时返回 404；用户不存在时为没有。</summary>
    /// <param name="tenant"><c>host</c> 或租户 Id。</param>
    /// <param name="userId">用户 Id。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    [Authorize(Policy = ApiPolicies.IdentityMachine)]
    [HttpGet("{tenant}/{userId:guid}/second-factor")]
    public Task<SecondFactorStatusOutputDto> GetAsync(string tenant, Guid userId, CancellationToken cancellationToken)
        => secondFactorStatus.GetForTenantUserAsync(tenant, userId, cancellationToken);
}
#endif
