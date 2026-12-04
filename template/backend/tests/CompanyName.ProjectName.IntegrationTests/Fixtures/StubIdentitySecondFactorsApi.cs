#if (RemoteTokenAuth)
using System.Net;
using System.Net.Http.Json;
using CompanyName.ProjectName.Infrastructure.Users;

namespace CompanyName.ProjectName.IntegrationTests.Fixtures;

/// <summary>在 HTTP 客户端边界替换 Identity 的第二因子状态查询，保留 Resource 的主体解析与响应读取。</summary>
internal sealed class StubIdentitySecondFactorsApi(
    Func<string, Guid, CancellationToken, Task<HttpResponseMessage>> respond) : IIdentitySecondFactorsApi
{
    public async Task<HttpResponseMessage> GetAsync(string tenant, Guid userId, CancellationToken cancellationToken = default)
        => await respond(tenant, userId, cancellationToken);

    public static HttpResponseMessage Status(bool hasSecondFactor) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { hasSecondFactor })
    };
}
#endif
