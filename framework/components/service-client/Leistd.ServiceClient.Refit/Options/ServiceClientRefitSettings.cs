using System.Text.Json;
using System.Text.Json.Serialization;
using Leistd.ServiceClient.Http;
using Leistd.ServiceClient.Refit.Responses;
using Refit;

namespace Leistd.ServiceClient.Refit.Options;

/// <summary>创建符合服务客户端错误契约的 <see cref="RefitSettings"/>。</summary>
/// <remarks>非成功响应转换为远端服务异常；只有返回 <c>ApiResponse&lt;T&gt;</c> 的方法在 <c>Error</c> 里以 Refit 的 <see cref="ApiException"/> 携带它。</remarks>
public static class ServiceClientRefitSettings
{
    /// <summary>创建统一配置的 <see cref="RefitSettings"/>。</summary>
    /// <param name="jsonOptions">自定义序列化选项；默认见 <see cref="CreateDefaultJsonOptions"/>。</param>
    /// <remarks>
    /// 发送阶段保留标准管道的异常分类与 .NET 原生取消语义，不再包装为 Refit 请求异常。
    /// <para><c>ExceptionFactory</c> 只作用于由 Refit 反序列化的返回形态：<c>Task&lt;T&gt;</c> 抛出
    /// <see cref="ServiceClient.Exceptions.RemoteServiceException"/>；<c>Task&lt;ApiResponse&lt;T&gt;&gt;</c> 与 <c>Task&lt;IApiResponse&lt;T&gt;&gt;</c> 不抛出，
    /// 远端错误经 <see cref="RemoteErrorExtensions.GetRemoteError"/> 读取。同名重载混用两种返回形态时，后者读不到远端错误，只有状态码。</para>
    /// 返回 <c>Task&lt;HttpResponseMessage&gt;</c> 的方法（文件下载等）拿到的是原始响应，
    /// 须自行调用 <c>EnsureRemoteSuccessAsync()</c> 完成错误还原。
    /// </remarks>
    public static RefitSettings Create(JsonSerializerOptions? jsonOptions = null)
    {
        // 设置可独立使用。未提供类型元数据的选项继续由反射解析。
        ReflectionSupport.EnsureRegistered();

        var settings = new RefitSettings
        {
            ContentSerializer = new SystemTextJsonContentSerializer(
                jsonOptions ?? CreateDefaultJsonOptions()),
            TransportExceptionFactory = static (_, exception, _) => exception,
        };
        settings.ExceptionFactory = async response =>
        {
            if (response.IsSuccessStatusCode)
            {
                return null;
            }

            var error = await response.CreateRemoteErrorAsync();
            return ApiResponseMethods.IsMatch(response.RequestMessage)
                ? await RemoteApiException.CreateAsync(response, error, settings)
                : error;
        };
        return settings;
    }

    /// <summary>创建 Web 默认值与字符串枚举组合的序列化选项。</summary>
    /// <remarks>
    /// <see cref="JsonSerializerDefaults.Web"/> 不带枚举字符串转换器，而被调方通常把枚举序列化成字符串。
    /// 读取侧对枚举名不区分大小写，数字取值仍然接受。
    /// </remarks>
    public static JsonSerializerOptions CreateDefaultJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
