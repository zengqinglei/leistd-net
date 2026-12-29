using Leistd.MultiTenancy.ConnectionStrings;
using Microsoft.Extensions.Options;

namespace Leistd.MultiTenancy.ServiceClient.Options;

// 回源全用相对地址。BaseAddress 可由启动后才推进的配置源（如宿主级设置）提供：启动时只要求填了就是绝对地址，
// 缺失在回源时报错；只约束本存储的客户端，通用 ServiceClient 选项仍可留空。
internal sealed class RemoteTenantConnectionClientOptionsValidator(string configSectionPath)
    : IValidateOptions<RemoteTenantConnectionClientOptions>
{
    public ValidateOptionsResult Validate(string? name, RemoteTenantConnectionClientOptions options)
    {
        var failures = new List<string>();
        if (!string.IsNullOrEmpty(options.BaseAddress) && !Uri.TryCreate(options.BaseAddress, UriKind.Absolute, out _))
        {
            failures.Add(
                $"{configSectionPath}:{nameof(RemoteTenantConnectionClientOptions.BaseAddress)} must be an absolute URI of the control plane.");
        }

        if (options.DatabaseDirectoryCacheLifetime <= TimeSpan.Zero
            || options.DatabaseDirectoryCacheLifetime > TenantRouteCacheOptions.MaximumCacheLifetime)
        {
            failures.Add(
                $"{configSectionPath}:{nameof(RemoteTenantConnectionClientOptions.DatabaseDirectoryCacheLifetime)} must be greater than zero and " +
                $"at most {TenantRouteCacheOptions.MaximumCacheLifetime} (was '{options.DatabaseDirectoryCacheLifetime}').");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
