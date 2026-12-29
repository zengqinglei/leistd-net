namespace Leistd.ServiceClient.Http;

/// <summary>服务客户端读取的 HTTP 请求选项。</summary>
public static class ServiceClientRequestOptions
{
    /// <summary>用于异常消息的原始路由模板，例如 <c>/api/items/{id}</c>。</summary>
    public static HttpRequestOptionsKey<string> RouteTemplate { get; } = new("Leistd.ServiceClient.RouteTemplate");
}
