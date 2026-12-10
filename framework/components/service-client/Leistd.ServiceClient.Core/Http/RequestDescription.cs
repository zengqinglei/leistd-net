namespace Leistd.ServiceClient.Http;

internal static class RequestDescription
{
    public static string Of(HttpRequestMessage? request) =>
        Of(request, out _);

    public static string Of(HttpRequestMessage? request, out bool hasRouteTemplate)
    {
        if (request is not null &&
            request.Options.TryGetValue(ServiceClientRequestOptions.RouteTemplate, out var template) &&
            !string.IsNullOrEmpty(template))
        {
            // 路径段可能含实参，模板已提供路由信息，地址部分只保留服务端点。
            var server = request.RequestUri is { IsAbsoluteUri: true } uri
                ? $" {uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)}"
                : string.Empty;
            hasRouteTemplate = true;
            return $"{request.Method}{server} (route: {template})";
        }

        hasRouteTemplate = false;
        return $"{request?.Method} {Address(request?.RequestUri)}";
    }

    // 查询串常带被查询人的标识，用户信息可能是凭据。
    private static string Address(Uri? uri)
    {
        if (uri is null)
        {
            return string.Empty;
        }

        if (uri.IsAbsoluteUri)
        {
            return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        }

        var value = uri.OriginalString;
        var end = value.IndexOfAny(['?', '#']);
        return end < 0 ? value : value[..end];
    }
}
