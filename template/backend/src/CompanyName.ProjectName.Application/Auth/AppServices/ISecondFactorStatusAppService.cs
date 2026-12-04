#if (OpenIddictServer)
using CompanyName.ProjectName.Application.Auth.Dtos;
using Leistd.Ddd.Application.Contracts.AppServices;

namespace CompanyName.ProjectName.Application.Auth.AppServices;

/// <summary>用户此刻有没有第二因子：授权端点据此决定去二次验证还是去登记，资源服务据此判定无因子豁免。</summary>
/// <remarks>
/// 口径与登录第二步相同（同一个方式解析器）：没有可用方式、且没有拒绝原因时才算"无因子"。
/// 开着第二步、此刻却一种都用不了（例如只开了邮箱验证码而发码不可用）有拒绝原因，算"有因子"：不豁免、不进登记，按登录的拒绝处理。
/// </remarks>
public interface ISecondFactorStatusAppService : IAppService
{
    /// <summary>当前租户内的用户是否有第二因子；用户不存在时为 false。</summary>
    Task<bool> HasSecondFactorAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>机器端点：在指定作用域内查询。租户不存在或已停用时以租户不存在拒绝（404）。</summary>
    /// <param name="tenant"><c>host</c> 或租户 Id。</param>
    /// <param name="userId">用户 Id。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<SecondFactorStatusOutputDto> GetForTenantUserAsync(
        string tenant, Guid userId, CancellationToken cancellationToken = default);
}
#endif
