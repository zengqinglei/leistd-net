using Leistd.ServiceClient.Http;
using Refit;

namespace Leistd.ServiceClient.Refit.Handlers;

internal sealed class RefitRouteTemplateHandler : DelegatingHandler
{
    private static readonly HttpRequestOptionsKey<string> RefitRouteTemplate =
        new(HttpRequestMessageOptions.RelativePathTemplate);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Options.TryGetValue(RefitRouteTemplate, out var template))
        {
            request.Options.Set(ServiceClientRequestOptions.RouteTemplate, template);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
