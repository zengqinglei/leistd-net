using Leistd.ServiceClient.Exceptions;
using Refit;

namespace Leistd.ServiceClient.Refit.Responses;

// ApiResponse<T>.Error 只收 ApiException，其他类型会被 Refit 丢弃，所以用它包住远端错误。
// 不用 ApiException.Create：响应是 problem+json 时它会换成 ValidationApiException，并丢掉内层异常。
internal sealed class RemoteApiException : ApiException
{
    private RemoteApiException(
        HttpRequestMessage request, HttpResponseMessage response, string content, RemoteServiceException error, RefitSettings settings)
        : base(error.Message, request, request.Method, content, response.StatusCode, response.ReasonPhrase, response.Headers, settings, error)
        => ContentHeaders = response.Content.Headers;

    public static async Task<RemoteApiException> CreateAsync(
        HttpResponseMessage response, RemoteServiceException error, RefitSettings settings)
    {
        // 读取远端错误时已缓冲响应体；那一步失败时原因在内层异常里，这里不再抛出
        string content;
        try
        {
            content = await response.Content.ReadAsStringAsync();
        }
        catch (Exception)
        {
            content = string.Empty;
        }

        content = settings.MaxExceptionContentLength is int limit ? content[..Math.Clamp(limit, 0, content.Length)] : content;
        var exception = new RemoteApiException(response.RequestMessage!, response, content, error, settings);
        settings.ExceptionRedactor?.Invoke(exception);
        return exception;
    }
}
