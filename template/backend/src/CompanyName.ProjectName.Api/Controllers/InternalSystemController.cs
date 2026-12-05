#if (OpenIddictServer)
using CompanyName.ProjectName.Api.Auth.Authorization;
using CompanyName.ProjectName.Application.Systems.AppServices;
using CompanyName.ProjectName.Application.Systems.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CompanyName.ProjectName.Api.Controllers;

/// <summary>资源服务以机器身份回源读取系统目录；与本人读取的 <c>GET /api/v1/systems</c> 同一份数据。</summary>
[Route("api/v1/internal/systems")]
public sealed class InternalSystemController(ISystemAppService systems) : BaseController
{
    [HttpGet]
    [Authorize(Policy = ApiPolicies.IdentityMachine)]
    public async Task<IReadOnlyList<SystemOutputDto>> GetListAsync(CancellationToken cancellationToken)
    {
        var result = await systems.GetListAsync(cancellationToken);
        return result.Select(system => system.IsCurrent && string.IsNullOrEmpty(system.HomeUrl)
            ? system with { HomeUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/" } : system).ToArray();
    }
}
#endif
