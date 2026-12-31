using System.Net;
using System.Text;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>拼出聊天平台的 JSON 响应。</summary>
internal static class ChatHttpResponses
{
    public static HttpResponseMessage Json(string json, int statusCode = 200) => new((HttpStatusCode)statusCode)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };
}
