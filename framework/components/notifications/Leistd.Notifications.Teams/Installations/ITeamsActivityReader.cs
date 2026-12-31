namespace Leistd.Notifications.Teams.Installations;

/// <summary>校验 Teams 发到机器人消息端点的回调，并解析其中的安装与移除事件。</summary>
/// <remarks>回调路由由宿主映射，须允许匿名访问：调用方身份由本类型按 Bot Connector 的签名校验。</remarks>
/// <example>
/// <code>
/// app.MapPost("/teams/messages", async (HttpRequest request, ITeamsActivityReader reader, CancellationToken ct) =&gt;
/// {
///     using var body = new StreamReader(request.Body);
///     var installation = await reader.ReadAsync(request.Headers.Authorization, await body.ReadToEndAsync(ct), appId, ct);
///     // 保存或删除 installation 对应的会话；与安装无关的事件为 null，同样返回 200
///     return Results.Ok();
/// }).AllowAnonymous();
/// </code>
/// </example>
public interface ITeamsActivityReader
{
    /// <summary>校验回调并返回安装或移除事件；与安装无关的事件返回 <see langword="null"/>，宿主仍应回 200。</summary>
    /// <param name="authorizationHeader">请求的 <c>Authorization</c> 头。</param>
    /// <param name="body">请求正文。</param>
    /// <param name="appId">机器人的应用 ID，须与令牌的受众一致。</param>
    /// <param name="ct">取消令牌。</param>
    /// <exception cref="UnauthorizedAccessException">没有令牌，或签名、签发方、受众、有效期、服务地址不符。</exception>
    Task<TeamsInstallation?> ReadAsync(string? authorizationHeader, string body, string appId, CancellationToken ct = default);
}
