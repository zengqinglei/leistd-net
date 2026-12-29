using System.Collections.Concurrent;
using Refit;

namespace Leistd.ServiceClient.Refit.Responses;

// 错误工厂只拿得到响应，不知道方法的返回形态；接口类型与方法名由 Refit 写在请求选项里，据此查一次并缓存。
// 请求选项里没有参数类型，同名重载的返回形态不一致时不匹配，优先保住 Task<T> 抛 RemoteServiceException 的契约。
internal static class ApiResponseMethods
{
    private static readonly HttpRequestOptionsKey<Type> InterfaceType = new(HttpRequestMessageOptions.InterfaceType);
    private static readonly HttpRequestOptionsKey<string> MethodName = new(HttpRequestMessageOptions.MethodName);
    private static readonly ConcurrentDictionary<(Type Interface, string Method), bool> Matches = new();

    public static bool IsMatch(HttpRequestMessage? request) =>
        request is not null
        && request.Options.TryGetValue(InterfaceType, out var type)
        && request.Options.TryGetValue(MethodName, out var method)
        && Matches.GetOrAdd((type, method), static key => ReturnsApiResponse(key.Interface, key.Method));

    private static bool ReturnsApiResponse(Type type, string method)
    {
        var candidates = type.GetInterfaces().Prepend(type)
            .SelectMany(candidate => candidate.GetMethods())
            .Where(candidate => candidate.Name == method)
            .ToList();
        return candidates.Count > 0 && candidates.TrueForAll(candidate =>
            candidate.ReturnType is { IsGenericType: true } returned
            && typeof(IApiResponse).IsAssignableFrom(returned.GetGenericArguments()[0]));
    }
}
