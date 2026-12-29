using System.Net;
using Leistd.MultiTenancy.Exceptions;
using Leistd.ServiceClient.Exceptions;
using Leistd.MultiTenancy.ConnectionStrings;
using Leistd.MultiTenancy.Errors;
using Leistd.MultiTenancy.Dtos;
using Leistd.MultiTenancy.ServiceClient.Options;
using Leistd.ServiceClient.Http;
using Microsoft.Extensions.Options;

namespace Leistd.MultiTenancy.ServiceClient.Stores;

// 回源控制面的机器端点，与端点共用 Core 里的线上 DTO。
// 只有带 Tenant:NotFound 的 404 翻成 null；其它 404（如前缀配错）与其余错误原样上抛，
// 不把“路由不对”或“控制面不可达”表现成“租户不存在”。
internal sealed class RemoteTenantConnectionStore(
    HttpClient httpClient,
    IOptions<RemoteTenantConnectionClientOptions> options,
    RemoteStoreRegistration registration)
    : ITenantConnectionConfigurationStore, ITenantDatabaseDirectory, ITenantConnectionNameDirectory
{
    public async Task<TenantConnectionLookupResult?> FindAsync(
        Guid tenantId,
        string name,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                $"{Prefix}/runtime/{tenantId}?name={Uri.EscapeDataString(name)}",
                cancellationToken);

            if (await IsTenantMissingAsync(response, cancellationToken))
            {
                return null;
            }

            // 空响应体由 ReadContentAsync 抛无效响应（对外 502），不会落到这里
            var remote = (await response.ReadContentAsync<TenantRuntimeConnectionOutputDto>(cancellationToken: cancellationToken))!;

            return new TenantConnectionLookupResult
            {
                TenantId = remote.TenantId,
                HasAnyConnection = remote.HasAnyConnection,
                Connection = remote.Connection is { } connection
                    ? new TenantConnectionConfiguration
                    {
                        TenantId = remote.TenantId,
                        Name = connection.Name,
                        ConnectionString = connection.ConnectionString,
                        Version = connection.Version
                    }
                    : null
            };
        }
        catch (ServiceClientException exception) when (ServiceClientFailureClassifier.IsUnavailable(exception))
        {
            throw new TenantConnectionUnavailableException(exception);
        }
    }

    public async Task<TenantMigrationConnectionListResult> GetListAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{Prefix}/migration?name={Uri.EscapeDataString(name)}", cancellationToken);
        // 空响应体由 ReadContentAsync 抛出，不会被当成“没有目标”
        var remote = (await response.ReadContentAsync<TenantMigrationConnectionListOutputDto>(cancellationToken: cancellationToken))!;
        return new TenantMigrationConnectionListResult(
            [.. remote.Connections.Select(x => new TenantMigrationConnection(x.TenantId, x.Name, x.ConnectionString))],
            [.. remote.FailedTenants.Select(x => new TenantDatabaseFailure(x.TenantId, x.Reason))]);
    }

    public async Task<TenantDatabaseListResult> GetDatabasesAsync(
        string name,
        bool activeOnly,
        CancellationToken cancellationToken = default)
    {
        // 只需读路由权限：响应不含连接串
        using var response = await httpClient.GetAsync(
            $"{Prefix}/databases?name={Uri.EscapeDataString(name)}&activeOnly={(activeOnly ? "true" : "false")}",
            cancellationToken);
        // 空响应体同样上抛，不当成“没有库”
        var remote = (await response.ReadContentAsync<TenantDatabaseListOutputDto>(cancellationToken: cancellationToken))!;
        return new TenantDatabaseListResult(
            [.. remote.Databases.Select(x => new TenantDatabaseEntry(x.Fingerprint, x.TenantIds))],
            [.. remote.FailedTenants.Select(x => new TenantDatabaseFailure(x.TenantId, x.Reason))]);
    }

    public async Task<IReadOnlyList<string>?> GetNamesAsync(
        Guid tenantId,
        string prefix,
        CancellationToken cancellationToken = default)
    {
        var normalized = TenantConnectionNames.Normalize(prefix);
        using var response = await httpClient.GetAsync(
            $"{Prefix}/names/{tenantId}?prefix={Uri.EscapeDataString(normalized)}", cancellationToken);
        if (await IsTenantMissingAsync(response, cancellationToken))
        {
            return null;
        }

        return (await response.ReadContentAsync<TenantConnectionNameListOutputDto>(cancellationToken: cancellationToken))!.Names;
    }

    // 其它 404（前缀配错、控制面还没有这条路由）照常抛出
    private static async Task<bool> IsTenantMissingAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            return false;
        }

        var error = await response.CreateRemoteErrorAsync(cancellationToken);
        return error.ErrorCode == MultiTenancyErrorCodes.NotFound ? true : throw error;
    }

    // 每次回源都经过这里：基址可由启动后才推进的配置源提供，没有时按实际键名报错，不发出相对地址请求
    private string Prefix => httpClient.BaseAddress is null
        ? throw new InvalidOperationException(
            $"{registration.ConfigSectionPath}:{nameof(RemoteTenantConnectionClientOptions.BaseAddress)} is required by the remote " +
            "tenant connection store and must be an absolute URI of the control plane.")
        : "/" + options.Value.RoutePrefix.Trim('/');
}
