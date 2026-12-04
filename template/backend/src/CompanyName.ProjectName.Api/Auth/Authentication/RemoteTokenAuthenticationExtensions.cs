#if (RemoteTokenAuth)
using CompanyName.ProjectName.Api.Options;
#if (ResourceBrowserSession)
using CompanyName.ProjectName.Api.Auth.Sessions;
using CompanyName.ProjectName.Application.Shared;
#endif
using Leistd.ServiceClient.AspNetCore;
using Leistd.Security.OpenIddict.Validation;
#if (ResourceBrowserSession)
using System.Text;
using Leistd.Security.AspNetCore.StepUp;
using Leistd.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
#endif
#if (ResourceBrowserSession)
using Microsoft.Extensions.DependencyInjection.Extensions;
#endif
using Microsoft.Extensions.Options;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;

namespace CompanyName.ProjectName.Api.Auth.Authentication;

/// <summary>资源服务的认证：远端签发方的 Bearer 校验，以及（带浏览器会话时）服务端 OIDC 会话。</summary>
internal static class RemoteTokenAuthenticationExtensions
{
    private const string RemoteIdentityConfigurationError =
        "Resource services require Authentication:Issuer (an absolute http(s) URI) and Authentication:Audience.";

    public static void AddRemoteTokenAuthentication(this WebApplicationBuilder builder)
    {
        // Resource 的机器 Bearer 与服务端 OIDC 会话使用同一签发方和资源受众。
        // 组合期不读这些值：缺失或格式错误由启动期校验报出键名，OpenIddict 与 OIDC 处理器在解析选项时才取值
        builder.Services.AddOptions<RemoteIdentityOptions>()
            .Bind(builder.Configuration.GetSection(RemoteIdentityOptions.SectionName))
            .Validate(options => options.IsUsable, RemoteIdentityConfigurationError)
#if (ResourceBrowserSession)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientId), ConfidentialClientConfigurationError("ClientId"))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ClientSecret), ConfidentialClientConfigurationError("ClientSecret"))
#endif
            .ValidateOnStart();

        builder.Services.AddOpenIddict()
            .AddValidation(options =>
            {
                options.UseSystemNetHttp();
                options.UseAspNetCore()
                    .DisableAccessTokenExtractionFromQueryString()
                    .DisableAccessTokenExtractionFromBodyForm();
            });
        // 签发方与受众在 OpenIddict 按 issuer 建配置管理器（PostConfigure）之前写入
        builder.Services.AddOptions<OpenIddictValidationOptions>()
            .Configure<IOptions<RemoteIdentityOptions>>((options, remoteIdentityOptions) =>
            {
                var remoteIdentity = remoteIdentityOptions.Value;
                if (!remoteIdentity.IsUsable)
                {
                    // 启动期校验会拒绝这份配置并报出键名
                    return;
                }

                options.Issuer = remoteIdentity.IssuerUri;
                options.Audiences.Add(remoteIdentity.Audience!);
            });
        builder.Services.AddSigningKeyRefresh();

        // 下游 Token Exchange 取经过验证的请求令牌：会话取服务端票据里的，Bearer 取验证后的
#if (ResourceBrowserSession)
#if (TenantWorkspace)
        // 本人目录回源直接取 Smart 票据，避免在工作区列表的 Token Exchange 取令牌时重入 Workspace。
        const string requestTokenScheme = "RequestAccessToken";
        builder.Services.AddAuthentication().AddPolicyScheme(requestTokenScheme, null, options =>
            options.ForwardDefaultSelector = context => WorkspaceAuthenticationHandler.IsHomeRequest(context.Request.Path)
                ? AuthenticationSchemeNames.Smart : AuthenticationSchemeNames.Workspace);
        builder.Services.AddAuthenticatedUserAccessTokenAccessor(requestTokenScheme);
#else
        builder.Services.AddAuthenticatedUserAccessTokenAccessor(AuthenticationSchemeNames.Smart);
#endif
#else
        builder.Services.AddUserAccessTokenAccessor(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
#endif

#if (ResourceBrowserSession)
        builder.AddResourceBrowserSession();
#else
        // 纯资源 API：只接受 Bearer。没有浏览器会话，也就没有 Cookie、OIDC 客户端与登录退出端点
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
        });
#endif
    }
#if (ResourceBrowserSession)

    private static string ConfidentialClientConfigurationError(string key) =>
        $"Authentication:{key} is required for the Resource OIDC confidential client.";

    // 有 Authorization 头只选 Bearer，失败不回退 Cookie；无头时选服务端 Cookie 会话，由机密 OIDC 客户端登录
    private static void AddResourceBrowserSession(this WebApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<ResourceSessionRefresher>();
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = AuthenticationSchemeNames.Smart;
            options.DefaultChallengeScheme = AuthenticationSchemeNames.Smart;
        })
        .AddPolicyScheme(AuthenticationSchemeNames.Smart, "Selects the request authentication scheme", options =>
            options.ForwardDefaultSelector = context => context.Request.Headers.ContainsKey("Authorization")
                ? OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme : AuthenticationSchemeNames.SessionCookie)
        .AddCookie(AuthenticationSchemeNames.SessionCookie, options =>
        {
            // 前缀取舍同 LocalIdentity 的会话 Cookie；时长与站点策略见 AuthenticationExtensions 的会话 Cookie 选项。
            options.Cookie.Name = builder.Environment.IsDevelopment() ? "CompanyName.ProjectName.Auth" : "__Host-Http-CompanyName.ProjectName.Auth";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.IsEssential = true;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Events.OnValidatePrincipal = context => context.HttpContext.RequestServices.GetRequiredService<ResourceSessionRefresher>().ValidateAsync(context);
            options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
            // 会话由 OIDC 登录签发，存入票据并写出 Cookie 之后才算登录成功。OIDC 处理器在 OnTokenValidated 之后还要校验
            // nonce 等参数，在那里清除的话，后面失败时也会连带删掉标记
            options.Events.OnSignedIn = context =>
            {
                ResourceSignOutMarker.Clear(context.HttpContext);
                return Task.CompletedTask;
            };
        })
        .AddOpenIdConnect(AuthenticationSchemeNames.OpenIdConnect, options =>
        {
            // 签发方、客户端与 scope 见下方按 RemoteIdentityOptions 的延后配置
            options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            options.SignInScheme = AuthenticationSchemeNames.SessionCookie;
            options.ResponseType = "code";
            // 与 Identity 的 RequestTokenLifetime 保持一致，为改密码、绑定 MFA 等登录步骤留出时间。
            options.RemoteAuthenticationTimeout = TimeSpan.FromHours(1);
            // OIDC 另有 nonce 时限，须覆盖同一笔交互式登录。
            options.ProtocolValidator.NonceLifetime = options.RemoteAuthenticationTimeout;
            options.SaveTokens = true;
            options.MapInboundClaims = false;
            // 会话主体只由 ValidateAccessTokenAsync 构建（登录在 OnTokenValidated，续期在 ResourceSessionRefresher），
            // 两条路同源。处理器的默认 ClaimActions 是给 id_token/userinfo 做映射的，却会在 OnTokenValidated 之后
            // 对换上的访问令牌主体再跑一遍，删掉 acr、aud、iss、exp 等——只删登录这一条路，首次续期后它们又回来
            options.ClaimActions.Clear();
            options.CallbackPath = "/api/v1/auth/signin";
            // 授权码随 302 回到回调的查询串，浏览器不再渲染一张无样式的自动提交中转页；
            // 防护靠一次性授权码、机密客户端、PKCE 与官方的 state/correlation/nonce 校验
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.SignedOutCallbackPath = "/api/v1/auth/signout";
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                // 显式退出之后，SSO 可能尚未结束：同一浏览器发起的下一次登录（包括其他标签页因 401 自动发起的）须重新认证
                if (ResourceSignOutMarker.IsSet(context.HttpContext))
                    context.ProtocolMessage.Prompt = OpenIdConnectPrompt.Login;
                // 二次验证：要求多因素；max_age 已由登录入口放进本次挑战的属性
                if (ResourceStepUpChallenge.IsStepUp(context.Properties))
                    context.ProtocolMessage.AcrValues = context.HttpContext.RequestServices
                        .GetRequiredService<IOptionsMonitor<StepUpOptions>>().CurrentValue.Acr;
                if (ResourceStepUpChallenge.IsPopup(context.Properties))
                    context.ProtocolMessage.Display = "popup";
                return Task.CompletedTask;
            };
            options.Events.OnRemoteFailure = context =>
            {
                // ASP.NET Core OIDC 以同一种异常报告这些失败，未提供可区分的错误码。
                var reason = context.Failure is AuthenticationFailureException
                {
                    Message: "OpenIdConnectAuthenticationHandler: message.State is null or empty."
                        or "Unable to unprotect the message.State."
                        or "Correlation failed."
                } ? "expired" : "error";
                context.HandleResponse();
                context.Response.Redirect("/auth/sign-in-failed?reason=" + reason);
                return Task.CompletedTask;
            };
            options.Events.OnAccessDenied = context =>
            {
                context.HandleResponse();
                context.Response.Redirect("/auth/sign-in-failed?reason=denied");
                return Task.CompletedTask;
            };
            options.Events.OnTokenValidated = async context =>
            {
                // tenant_id 等资源声明在签发方的访问令牌中，不能假定 ID token 也带这些字段。
                var principal = await ResourceSessionRefresher.ValidateAccessTokenAsync(context.HttpContext,
                    context.TokenEndpointResponse!.AccessToken, context.HttpContext.RequestAborted);
                // 二次验证回来的必须是发起时的同一个人：认证中心的当前用户已换成别人时不签入，原会话不变
                if (ResourceStepUpChallenge.IsStepUp(context.Properties) && !ResourceStepUpChallenge.Matches(context.Properties!,
                        principal, context.HttpContext.RequestServices.GetRequiredService<IOptions<ClaimTypeOptions>>().Value))
                {
                    context.Fail("The step-up sign-in returned a different user.");
                    return;
                }

                context.Principal = principal;
                context.Properties!.IsPersistent = false;
            };
            // 登录挑战用官方默认的 302（参数本可公开）；只有退出以自动提交的表单 POST 发往 Identity，
            // id_token_hint 不进地址栏、历史记录与 Referer
            options.Events.OnRedirectToIdentityProviderForSignOut = async context =>
            {
                var message = context.ProtocolMessage;
                // 保留 id_token_hint：Identity 据其中的会话标识判断能否免确认退出；client_id 在 hint 缺失时关联退出回调
                message.ClientId = context.Options.ClientId;
                if (string.IsNullOrEmpty(message.IssuerAddress))
                    throw new InvalidOperationException("Cannot redirect to the end session endpoint, the configuration may be missing or invalid.");

                // 事件先于官方管线封装 state：接管输出就照它的做法，先存下调用方放的 state，再封装，退出回调据此取回最终落点
                if (!string.IsNullOrEmpty(message.State))
                    context.Properties.Items[OpenIdConnectDefaults.UserstatePropertiesKey] = message.State;
                message.State = context.Options.StateDataFormat.Protect(context.Properties);
                var content = Encoding.UTF8.GetBytes(message.BuildFormPost());
                var response = context.Response;
                response.ContentLength = content.Length;
                response.ContentType = "text/html;charset=UTF-8";
                response.Headers.CacheControl = "no-cache, no-store";
                response.Headers.Pragma = "no-cache";
                response.Headers.Expires = "Thu, 01 Jan 1970 00:00:00 GMT";
                context.HandleResponse();
                await response.Body.WriteAsync(content, context.HttpContext.RequestAborted);
            };
        });
        builder.Services.AddOptions<OpenIdConnectOptions>(AuthenticationSchemeNames.OpenIdConnect)
            .Configure<IOptions<RemoteIdentityOptions>>((options, remoteIdentityOptions) =>
            {
                var remoteIdentity = remoteIdentityOptions.Value;
                options.Authority = remoteIdentity.Issuer;
                options.ClientId = remoteIdentity.ClientId;
                options.ClientSecret = remoteIdentity.ClientSecret;
                options.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile", "email", "roles", "offline_access", remoteIdentity.Scope ?? remoteIdentity.Audience })
                    if (!string.IsNullOrWhiteSpace(scope)) options.Scope.Add(scope);
            });
    }
#endif
}
#endif
