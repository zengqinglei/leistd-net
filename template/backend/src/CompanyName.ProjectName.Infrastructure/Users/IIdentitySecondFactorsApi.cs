#if (RemoteTokenAuth)
using Refit;

namespace CompanyName.ProjectName.Infrastructure.Users;

/// <summary>以机器身份向 Identity 查询用户当前是否有可用的第二因子，供二次验证的无因子豁免。</summary>
/// <remarks>响应体为 <c>{ "hasSecondFactor": bool }</c>：没有可用方式、且没有拒绝原因时才为 false。</remarks>
public interface IIdentitySecondFactorsApi
{
    [Get("/api/v1/internal/users/{tenant}/{userId}/second-factor")]
    Task<HttpResponseMessage> GetAsync(string tenant, Guid userId, CancellationToken cancellationToken = default);
}
#endif
