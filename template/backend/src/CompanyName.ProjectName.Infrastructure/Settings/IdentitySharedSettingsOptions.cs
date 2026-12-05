#if (RemoteTokenAuth)
using Leistd.Settings.ServiceClient.Options;

namespace CompanyName.ProjectName.Infrastructure.Settings;

/// <summary>读取 Identity 共享设置的客户端配置，复用 <c>Leistd:ServiceClients:Identity</c> 的地址与机器 scope。</summary>
/// <remarks><c>FreshFor</c>（默认 1 分钟）与 <c>MaxStaleness</c>（默认 1 小时）同在该配置节下。</remarks>
public sealed class IdentitySharedSettingsOptions : SharedSettingsClientOptions;
#endif
