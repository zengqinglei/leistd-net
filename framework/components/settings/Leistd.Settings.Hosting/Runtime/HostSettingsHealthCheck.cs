using Leistd.Settings.Hosting.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Leistd.Settings.Hosting.Runtime;

// 首次成功应用前进程在用部署配置运行，回落值已删除的键此时为空：报 Unhealthy 让就绪探针挡住流量。
// 成功应用过后保持就绪：之后某次读取失败或新组被拒时，沿用的仍是一组已接受的值。
internal sealed class HostSettingsHealthCheck(HostSettingsConfigurationProvider configuration) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(configuration.HasApplied
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(
                context.Registration.FailureStatus,
                "Host settings have not been applied yet; the deployment configuration is in effect."));
}
