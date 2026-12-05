#if (RemoteTokenAuth)
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using CompanyName.ProjectName.Infrastructure.Settings;
using Microsoft.Extensions.Http;

namespace CompanyName.ProjectName.IntegrationTests.Fixtures;

/// <summary>Identity 共享设置端点的替身：按租户段返回敏感操作二次验证两项，可模拟暂不可达。</summary>
/// <remarks>
/// 只替换传输：读取器、缓存、旧值与兜底照常走共享设置组件。没有设过的租户返回 Identity 的代码默认值（开启、5 分钟）。
/// </remarks>
internal sealed class IdentitySharedSettingsStub : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Dictionary<string, string?>> values = new(StringComparer.Ordinal);

    /// <summary>为真时一律回 503（暂不可达）。</summary>
    public bool Unavailable { get; set; }

    /// <summary>收到的读取请求的租户段（含不可达时的）。</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>设置某租户段（<c>host</c> 或租户 Id）的一项值；读取器在新鲜期过后才会看到。</summary>
    public void Set(Guid? tenantId, string name, string value) =>
        values.GetOrAdd(tenantId?.ToString() ?? "host", _ => Defaults())[name] = value;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var tenant = Uri.UnescapeDataString(request.RequestUri!.Segments[^1]);
        Requests.Enqueue(tenant);
        if (Unavailable)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var current = values.TryGetValue(tenant, out var stored) ? stored : Defaults();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { values = new Dictionary<string, string?>(current) })
        });
    }

    private static Dictionary<string, string?> Defaults() => new(StringComparer.Ordinal)
    {
        [IdentitySharedSettings.RecentVerificationEnabled] = "true",
        [IdentitySharedSettings.RecentVerificationWindowMinutes] = "5"
    };

    /// <summary>把共享设置客户端的出站请求交给替身，并摘掉取机器令牌与弹性重试（测试宿主里没有 Identity 可取令牌）。</summary>
    internal sealed class Route(IdentitySharedSettingsStub stub) : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            if (builder.Name != IdentitySharedSettings.Provider) return;
            builder.PrimaryHandler = stub;
            var bypassed = builder.AdditionalHandlers
                .Where(handler => handler.GetType().Name is "ClientCredentialsDelegatingHandler" or "ResilienceHandler")
                .ToList();
            foreach (var handler in bypassed) builder.AdditionalHandlers.Remove(handler);
        };
    }
}
#endif
