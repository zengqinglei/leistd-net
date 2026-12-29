using Leistd.ServiceClient.Exceptions;
using Refit;

namespace Leistd.ServiceClient.Refit.Responses;

/// <summary>读取 Refit 响应包装里的远端错误。</summary>
public static class RemoteErrorExtensions
{
    /// <summary>取非成功响应还原出的远端错误；响应成功，或失败不是来自远端的非成功响应（如反序列化失败）时为 <see langword="null"/>。</summary>
    /// <remarks>与 <c>Task&lt;T&gt;</c> 方法抛出的是同一个类型，状态、错误码、远端 traceId 与字段错误的含义一致。</remarks>
    /// <example>
    /// <code>
    /// using var response = await api.CreateAsync(input, ct);
    /// if (response.GetRemoteError() is { ErrorCode: "Order:Duplicated" })
    /// {
    ///     return;
    /// }
    /// </code>
    /// </example>
    /// <param name="response">按 <c>ServiceClientRefitSettings.Create()</c> 配置的客户端返回的响应。</param>
    public static RemoteServiceException? GetRemoteError(this IApiResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return response.Error?.InnerException as RemoteServiceException;
    }
}
