using System.Net.Http.Json;
using Leistd.ServiceClient.Exceptions;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using OpenIddict.Client.SystemNetHttp;
using static OpenIddict.Client.OpenIddictClientEvents;
using static OpenIddict.Client.SystemNetHttp.OpenIddictClientSystemNetHttpHandlers;

namespace Leistd.ServiceClient.OAuth.Handlers;

// 在官方处理器之前接手响应解析与状态校验：官方把读取失败、非成功且无 OAuth 错误、内容类型不支持一律拒绝为
// server_error，这里保留真实远端状态与错误来源（RemoteServiceException / ServiceClientException），供令牌缓存分类；
// 调用方取消照常抛出（7.x 官方会把它当成 JSON 不合法）。日志只记状态、类型与长度，不记正文；
// 级别按最终结果：暂时故障（IsUnavailable）记 Warning，其余记 Error。
// 升级 OpenIddict 时一并复核取消传播与真实失败来源的契约。
internal static class ResponseFailureGuard
{
    // 框架注册的 Client 实际经过的响应：发现文档、JWKS、令牌请求（机器令牌与 Token Exchange）。
    internal static IEnumerable<OpenIddictClientHandlerDescriptor> Descriptors { get; } =
    [
        ExtractJson<ExtractConfigurationResponseContext>.Descriptor,
        ExtractJson<ExtractJsonWebKeySetResponseContext>.Descriptor,
        ExtractJson<ExtractTokenResponseContext>.Descriptor,
        ValidateStatus<ExtractConfigurationResponseContext>.Descriptor,
        ValidateStatus<ExtractJsonWebKeySetResponseContext>.Descriptor,
        ValidateStatus<ExtractTokenResponseContext>.Descriptor
    ];

    // 与官方 OpenIddictHelpers.IsFatal（7.8.0）同一判据，取反：致命异常照常向外抛，不能被转写成一次普通的协议失败。
    // 内层异常与聚合异常逐个检查，包在 HttpRequestException 里的内存耗尽同样算致命。
    internal static bool IsRecoverable(Exception exception) => !IsFatal(exception);

    // 对端停机、限流等会自行恢复的失败记 Warning；凭据、范围、地址等配置性错误记 Error
    internal static LogLevel LevelOf(ServiceClientException exception) =>
        ServiceClientFailureClassifier.IsUnavailable(exception) ? LogLevel.Warning : LogLevel.Error;

    private static bool IsFatal(Exception exception)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        return exception switch
        {
            ThreadAbortException => true,
            OutOfMemoryException and not InsufficientMemoryException => true,
            AggregateException { InnerExceptions: var exceptions } => exceptions.Any(IsFatal),
            { InnerException: { } inner } => IsFatal(inner),
            _ => false
        };
    }

    internal sealed class ExtractJson<TContext> : IOpenIddictClientHandler<TContext> where TContext : BaseExternalContext
    {
        public static OpenIddictClientHandlerDescriptor Descriptor { get; }
            = OpenIddictClientHandlerDescriptor.CreateBuilder<TContext>()
                .AddFilter<OpenIddictClientSystemNetHttpHandlerFilters.RequireHttpUri>()
                .UseSingletonHandler<ExtractJson<TContext>>()
                .SetOrder(ExtractJsonHttpResponse<TContext>.Descriptor.Order - 1)
                .SetType(OpenIddictClientHandlerType.Custom)
                .Build();

        public async ValueTask HandleAsync(TContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.Transaction.Response is not null) return;
            // 缺少 HTTP 响应或不是 JSON 时交回官方处理器，由它按原有规则处理或报错。
            if (context.Transaction.GetHttpResponseMessage() is not { } response || !IsJson(response)) return;
            try
            {
                // 解析成功后官方处理器见到已有响应即跳过；取消（调用方令牌已取消）不捕获，照常向外传播。
                context.Transaction.Response = await response.Content.ReadFromJsonAsync(
                    OpenIddictSerializer.Default.Response, context.CancellationToken);
            }
            catch (Exception exception) when (IsRecoverable(exception) &&
                (exception is not OperationCanceledException || !context.CancellationToken.IsCancellationRequested))
            {
                ServiceClientException failure = !response.IsSuccessStatusCode
                    ? new RemoteServiceException("The token dependency returned an error response.", (int)response.StatusCode)
                    : new ServiceClientException("The remote server returned an invalid JSON response.",
                        failureKind: ServiceClientFailureKind.InvalidResponse);
                // 异常消息可能带出负载片段，只记类型（JsonException 是正文不合法，其余是读取正文时的 I/O、编码或超时故障）。
                context.Logger.Log(LevelOf(failure), "The remote server returned a response that could not be read as JSON " +
                    "(status {StatusCode}, content type {ContentType}, {Length} bytes, {ExceptionType}).",
                    (int) response.StatusCode, response.Content.Headers.ContentType?.MediaType,
                    response.Content.Headers.ContentLength, exception.GetType().Name);
                throw failure;
            }
            if (!response.IsSuccessStatusCode || !string.IsNullOrEmpty(context.Transaction.Response?.Error))
            {
                var error = context.Transaction.Response?.Error;
                var oauthError = context is ExtractTokenResponseContext && !string.IsNullOrEmpty(error);
                var failure = new RemoteServiceException($"The remote server returned HTTP {(int)response.StatusCode} ({error}).",
                    (int)response.StatusCode, error)
                { IsOAuthError = oauthError };
                // 令牌端点的 invalid_grant 是用户凭据失效（会话结束、令牌过期），属于预期情况，不按故障告警
                context.Logger.Log(oauthError && error == OpenIddictConstants.Errors.InvalidGrant ? LogLevel.Information : LevelOf(failure),
                    "The remote server returned HTTP {StatusCode} ({Error}).", (int)response.StatusCode, error);
                throw failure;
            }
        }

        // 与官方判定一致：application/json，或带 +json 结构化语法后缀的任意类型
        private static bool IsJson(HttpResponseMessage response) =>
            response.Content.Headers.ContentType?.MediaType is { } type &&
            (string.Equals(type, "application/json", StringComparison.OrdinalIgnoreCase) ||
             type.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    }

    internal sealed class ValidateStatus<TContext> : IOpenIddictClientHandler<TContext> where TContext : BaseExternalContext
    {
        public static OpenIddictClientHandlerDescriptor Descriptor { get; }
            = OpenIddictClientHandlerDescriptor.CreateBuilder<TContext>()
                .AddFilter<OpenIddictClientSystemNetHttpHandlerFilters.RequireHttpUri>()
                .UseSingletonHandler<ValidateStatus<TContext>>()
                .SetOrder(ValidateHttpResponse<TContext>.Descriptor.Order - 1)
                .SetType(OpenIddictClientHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(TContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.Transaction.GetHttpResponseMessage() is not { } response) return ValueTask.CompletedTask;
            if (response.IsSuccessStatusCode && context.Transaction.Response is not null) return ValueTask.CompletedTask;
            ServiceClientException failure = !response.IsSuccessStatusCode
                ? new RemoteServiceException("The remote server returned an error response.", (int)response.StatusCode)
                : new ServiceClientException("The remote server returned an unsupported response.",
                    failureKind: ServiceClientFailureKind.InvalidResponse);
            context.Logger.Log(LevelOf(failure), "The remote server returned HTTP {StatusCode} with an unsupported response (content type {ContentType}, {Length} bytes).",
                (int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentLength);
            throw failure;
        }
    }
}
