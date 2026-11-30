#if (ResourceBrowserSession)
namespace CompanyName.ProjectName.Api.Auth.Sessions;

/// <summary>
/// 本浏览器的上一次退出是显式退出。退出先结束本地会话，再去 Identity 结束 SSO；两步之间，
/// 以及 end-session 没走完（Identity 不可达、中途关闭标签页）时，SSO 仍然有效。
/// 带着这个标记的下一次登录挑战要求 <c>prompt=login</c>，同一浏览器的其他标签页因 401 自动登录时，
/// 就不会被 SSO 静默放行。重新登录成功后清除。
/// </summary>
internal static class ResourceSignOutMarker
{
    // 要覆盖 Identity「保持登录」的最长档（KeepSignedInDays 上限 365 天）：浏览器重开后，SSO 会话可能仍在
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);

    public static void Set(HttpContext context) =>
        context.Response.Cookies.Append(Name(context), "1", Options(context, DateTimeOffset.UtcNow.Add(Lifetime)));

    public static bool IsSet(HttpContext context) => context.Request.Cookies.ContainsKey(Name(context));

    public static void Clear(HttpContext context)
    {
        if (IsSet(context)) context.Response.Cookies.Delete(Name(context), Options(context, expires: null));
    }

    // 命名与安全属性和会话 Cookie 保持一致
    private static string Name(HttpContext context) => IsDevelopment(context)
        ? "CompanyName.ProjectName.SignedOut"
        : "__Host-Http-CompanyName.ProjectName.SignedOut";

    private static CookieOptions Options(HttpContext context, DateTimeOffset? expires) => new()
    {
        Path = "/",
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = !IsDevelopment(context) || context.Request.IsHttps,
        Expires = expires
    };

    private static bool IsDevelopment(HttpContext context) =>
        context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
}
#endif
