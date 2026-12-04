#if (RemoteTokenAuth)
using Leistd.ServiceClient.Options;

namespace CompanyName.ProjectName.Infrastructure.Users;

/// <summary>第二因子状态查询客户端，复用 Identity 地址与机器 scope 配置。</summary>
public sealed class IdentitySecondFactorsClientOptions : ServiceClientOptions;
#endif
