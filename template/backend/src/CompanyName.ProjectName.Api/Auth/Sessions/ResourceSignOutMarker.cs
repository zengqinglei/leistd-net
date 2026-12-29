#if (ResourceBrowserSession)
using System.Globalization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CompanyName.ProjectName.Api.Auth.Sessions;

/// <summary>
/// 本浏览器的上一次退出是显式退出。退出先结束本地会话，再去 Identity 结束 SSO；两步之间，
/// 以及 end-session 没走完（Identity 不可达、中途关闭标签页）时，SSO 仍然有效。
/// 标记存退出时刻，下一次登录挑战据此只认退出之后的认证：同一浏览器的其他标签页因 401 自动登录时，
/// 不会被退出前的 SSO 静默放行；退出后已在 Identity 重新登录的人不用再登一次。重新登录成功后清除。
/// </summary>
internal static class ResourceSignOutMarker
{
    // 要覆盖 Identity「保持登录」的最长档（KeepSignedInDays 上限 365 天）：浏览器重开后，SSO 会话可能仍在
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);

    // 退出不久时 max_age 太短，用户刚输完凭据、跳转稍慢就又超龄；这段时间内改用 prompt=login，它凭重新认证证明放行。
    // 登录途中还要登记第二因子的，耗时可能仍超过 max_age，会多登一次
    private const long MinimumMaxAgeSeconds = 30;

    public static void Set(HttpContext context) =>
        context.Response.Cookies.Append(Name(context), Now(context).ToString(CultureInfo.InvariantCulture), Options(context, Lifetime));

    /// <summary>按退出时刻收紧本次登录挑战；没有标记时不改。</summary>
    public static void ApplyTo(HttpContext context, OpenIdConnectMessage challenge)
    {
        if (!context.Request.Cookies.TryGetValue(Name(context), out var value)) return;

        // 解析不出时刻（含只存 "1" 的旧标记）或时刻在将来时分不清认证先后，一律重新登录
        var elapsed = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var signedOutAt)
                      && signedOutAt > 1
            ? Now(context) - signedOutAt
            : 0;
        if (elapsed < MinimumMaxAgeSeconds)
        {
            challenge.Prompt = OpenIdConnectPrompt.Login;
            return;
        }

        // 二次验证的挑战自带 max_age，取较小的
        if (long.TryParse(challenge.MaxAge, NumberStyles.None, CultureInfo.InvariantCulture, out var requested))
            elapsed = Math.Min(elapsed, requested);
        challenge.MaxAge = elapsed.ToString(CultureInfo.InvariantCulture);
    }

    public static void Clear(HttpContext context)
    {
        if (context.Request.Cookies.ContainsKey(Name(context))) context.Response.Cookies.Delete(Name(context), Options(context, maxAge: null));
    }

    private static long Now(HttpContext context) =>
        context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();

    // 命名与安全属性和会话 Cookie 保持一致
    private static string Name(HttpContext context) => IsDevelopment(context)
        ? "CompanyName.ProjectName.SignedOut"
        : "__Host-Http-CompanyName.ProjectName.SignedOut";

    private static CookieOptions Options(HttpContext context, TimeSpan? maxAge) => new()
    {
        Path = "/",
        HttpOnly = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Secure = !IsDevelopment(context) || context.Request.IsHttps,
        MaxAge = maxAge
    };

    private static bool IsDevelopment(HttpContext context) =>
        context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
}
#endif
