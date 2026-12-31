using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>本机回环服务加出站追踪监听：看真实的 HTTP 处理器把哪些地址写进追踪数据。</summary>
internal sealed class HttpTraceProbe : IAsyncDisposable
{
    private readonly WebApplication _server;
    private readonly ActivityListener _listener;
    private readonly ConcurrentQueue<string> _tracedUrls = new();

    private HttpTraceProbe(WebApplication server)
    {
        _server = server;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _tracedUrls.Enqueue($"{activity.GetTagItem("url.full")}")
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public string BaseUrl => _server.Urls.Single();

    /// <summary>服务收到的请求路径。</summary>
    public ConcurrentQueue<string> ReceivedPaths { get; } = new();

    // 监听器是进程级的，并行用例的请求也会进来：只取发往本服务的
    public IEnumerable<string> TracedUrls => _tracedUrls.Where(url => url.StartsWith(BaseUrl, StringComparison.Ordinal));

    public static async Task<HttpTraceProbe> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var server = builder.Build();
        var probe = new HttpTraceProbe(server);
        server.Run(async context =>
        {
            probe.ReceivedPaths.Enqueue(context.Request.Path);
            await context.Response.WriteAsJsonAsync(new { code = 0 });
        });
        await server.StartAsync();
        return probe;
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Dispose();
        await _server.DisposeAsync();
    }
}
