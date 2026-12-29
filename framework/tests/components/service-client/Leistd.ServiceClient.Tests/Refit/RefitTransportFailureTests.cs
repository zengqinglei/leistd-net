using System.IO.Pipelines;
using Leistd.ExceptionHandling;
using Leistd.ExceptionHandling.AspNetCore;
using Leistd.ServiceClient.Exceptions;
using Leistd.ServiceClient.Options;
using Leistd.ServiceClient.Refit;
using Leistd.ServiceClient.Refit.Options;
using Leistd.TestBase.Doubles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Polly;
using Refit;
using Xunit;

namespace Leistd.ServiceClient.Tests.Refit;

public sealed class RefitTransportFailureTests
{
    [Theory]
    [InlineData(ServiceClientFailureKind.Configuration, 500)]
    [InlineData(ServiceClientFailureKind.Unknown, 500)]
    [InlineData(ServiceClientFailureKind.InvalidResponse, 502)]
    [InlineData(ServiceClientFailureKind.RemoteFailure, 502)]
    [InlineData(ServiceClientFailureKind.Unavailable, 503)]
    [InlineData(ServiceClientFailureKind.Timeout, 504)]
    public async Task Classified_pipeline_failures_reach_the_http_boundary(
        ServiceClientFailureKind kind, int expectedStatus)
    {
        var failure = new ServiceClientException("private upstream details", failureKind: kind);
        using var host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                Register(services, new FailureHandler(failure));
                // 客户端登记自己的映射，宿主不补写组件映射。
                services.AddGlobalExceptionHandler(_ => { });
            })
            .Configure(app =>
            {
                app.UseGlobalExceptionHandler();
                app.Run(async context =>
                {
                    await context.RequestServices.GetRequiredService<IFailureApi>().GetAsync();
                });
            })).StartAsync();

        using var response = await host.GetTestClient().GetAsync("/");
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.DoesNotContain("private upstream", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connection_failures_keep_the_component_classification(bool wrappedResponse)
    {
        var cause = new HttpRequestException(HttpRequestError.ConnectionError, "connection refused");
        using var provider = Build(new FailureHandler(cause));

        var failure = await Assert.ThrowsAsync<ServiceClientException>(
            () => InvokeAsync(provider.GetRequiredService<IFailureApi>(), wrappedResponse));

        Assert.Equal(ServiceClientFailureKind.Unavailable, failure.FailureKind);
        Assert.Same(cause, failure.InnerException);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public async Task Dot_segments_in_route_parameters_are_rejected_before_sending(string id)
    {
        var handler = new CapturingHttpMessageHandler();
        using var provider = Build(handler);
        var api = provider.GetRequiredService<IFailureApi>();

        await Assert.ThrowsAsync<ArgumentException>(() => api.GetItemAsync(id, "query"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Transport_failure_message_includes_the_route_template_without_argument_values()
    {
        const string id = "private-path-value";
        const string query = "private-query-value";
        var cause = new HttpRequestException(HttpRequestError.ConnectionError,
            $"Connection refused for /probe/{id}?query={query}.");
        using var provider = Build(new FailureHandler(cause));
        var api = provider.GetRequiredService<IFailureApi>();

        var failure = await Assert.ThrowsAsync<ServiceClientException>(() => api.GetItemAsync(id, query));

        Assert.Equal("GET http://failure-service (route: /probe/{id}) invocation failed.", failure.Message);
        Assert.Same(cause, failure.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Classified_authentication_failures_are_not_wrapped_again(bool wrappedResponse)
    {
        var cause = new ServiceClientException("token exchange rejected",
            failureKind: ServiceClientFailureKind.RemoteFailure);
        using var provider = Build(new FailureHandler(cause));

        var failure = await Assert.ThrowsAsync<ServiceClientException>(
            () => InvokeAsync(provider.GetRequiredService<IFailureApi>(), wrappedResponse));

        Assert.Same(cause, failure);
    }

    /// <summary>管道内处理器抛出的业务异常是本服务对调用方的语义，两种返回形态都原样传出，不包成上游故障。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Business_failures_from_the_pipeline_pass_through_unchanged(bool wrappedResponse)
    {
        var cause = new BusinessException("Demo:Rejected", "Rejected by a pipeline handler.");
        using var provider = Build(new FailureHandler(cause));

        var failure = await Assert.ThrowsAsync<BusinessException>(
            () => InvokeAsync(provider.GetRequiredService<IFailureApi>(), wrappedResponse));

        Assert.Same(cause, failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Caller_cancellation_keeps_the_native_contract(bool wrappedResponse)
    {
        var handler = new WaitingHandler();
        using var provider = Build(handler);
        using var cancellation = new CancellationTokenSource();
        var call = InvokeAsync(provider.GetRequiredService<IFailureApi>(), wrappedResponse, cancellation.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Client_timeout_keeps_the_native_contract()
    {
        using var provider = Build(new WaitingHandler(), builder => builder.ConfigureHttpClient(
            client => client.Timeout = TimeSpan.FromMilliseconds(200)));

        var failure = await Assert.ThrowsAsync<TaskCanceledException>(
            () => provider.GetRequiredService<IFailureApi>().GetAsync().WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.IsType<TimeoutException>(failure.InnerException);
    }

    [Fact]
    public async Task A_stalled_response_body_times_out_without_canceling_the_caller()
    {
        var settings = ServiceClientRefitSettings.Create();
        settings.ResponseBodyTimeout = TimeSpan.FromMilliseconds(200);
        var pipe = new Pipe();
        await using var writer = pipe.Writer.AsStream();
        var handler = new CapturingHttpMessageHandler
        {
            Responder = _ => new HttpResponseMessage { Content = new StreamContent(pipe.Reader.AsStream()) },
        };
        using var provider = Build(handler, settings: settings);
        using var caller = new CancellationTokenSource();
        var api = provider.GetRequiredService<IFailureApi>();

        var failure = await Assert.ThrowsAsync<TaskCanceledException>(
            () => api.GetAsync(caller.Token).WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.False(caller.IsCancellationRequested);
        Assert.IsType<TimeoutException>(failure.InnerException);
        Assert.Equal(ServiceClientFailureKind.Timeout, ServiceClientFailureClassifier.Classify(failure));
    }

    [Fact]
    public async Task Resilience_timeout_keeps_the_component_classification()
    {
        using var provider = Build(new WaitingHandler(), builder => builder.AddResilienceHandler(
            "timeout", pipeline => pipeline.AddTimeout(TimeSpan.FromMilliseconds(200))));

        var failure = await Assert.ThrowsAsync<ServiceClientException>(
            () => provider.GetRequiredService<IFailureApi>().GetAsync().WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(ServiceClientFailureKind.Timeout, failure.FailureKind);
    }

    private static ServiceProvider Build(HttpMessageHandler handler, Action<IHttpClientBuilder>? configure = null,
        RefitSettings? settings = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        var builder = Register(services, handler, settings);
        configure?.Invoke(builder);
        return services.BuildServiceProvider();
    }

    private static IHttpClientBuilder Register(IServiceCollection services, HttpMessageHandler handler,
        RefitSettings? settings = null) =>
        services.AddRefitServiceClient<IFailureApi, FailureOptions>(
                "Failure", options => options.BaseAddress = "http://failure-service", settings: settings)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

    private static async Task InvokeAsync(IFailureApi api, bool wrappedResponse,
        CancellationToken cancellationToken = default)
    {
        if (wrappedResponse)
        {
            using var response = await api.GetResponseAsync(cancellationToken);
        }
        else
        {
            await api.GetAsync(cancellationToken);
        }
    }

    public sealed class FailureOptions : ServiceClientOptions;

    public interface IFailureApi
    {
        [Get("/probe/{id}")]
        Task<string> GetItemAsync(string id, [Query] string query);

        [Get("/probe")]
        Task<string> GetAsync(CancellationToken cancellationToken = default);

        [Get("/probe")]
        Task<ApiResponse<string>> GetResponseAsync(CancellationToken cancellationToken = default);
    }

    private sealed class FailureHandler(Exception failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromException<HttpResponseMessage>(failure);
    }

    private sealed class WaitingHandler : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }
}
