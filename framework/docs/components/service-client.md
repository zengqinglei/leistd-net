# 出站 HTTP 客户端

本系统内部服务与第三方的出站 HTTP 共用一套管道：传输故障分类、关联标识、远端错误还原与配置绑定；调用内部服务另有 OAuth 机器认证与用户令牌交换。Refit 是默认的业务客户端编写方式。

## 何时使用

| 场景 | 入口 | 包 |
| --- | --- | --- |
| Refit 业务客户端 | `AddRefitServiceClient` | `Leistd.ServiceClient.Refit` |
| 手写客户端与错误读取 | `AddServiceClient`、`ReadContentAsync`、`EnsureRemoteSuccessAsync` | `Leistd.ServiceClient.Core` |
| 工作负载身份与机器令牌 | `AddServiceAuthentication`、`AddClientCredentials` | `Leistd.ServiceClient.OAuth` |
| 单跳用户委托 | `AddTokenExchange` | `Leistd.ServiceClient.OAuth` |
| 当前请求的用户访问令牌 | `AddUserAccessTokenAccessor` 或 `AddAuthenticatedUserAccessTokenAccessor` | `Leistd.ServiceClient.AspNetCore` |
| 第三方 HTTP 接口（自带认证、非 Leistd 错误格式） | `AddServiceClient` 加自写认证处理器，见[第三方接入](#第三方接入) | `Leistd.ServiceClient.Core` |

Core 的 `IUserAccessTokenAccessor` 只定义证明来源，不依赖 ASP.NET Core 或 OpenIddict。OAuth 复用官方 OpenIddict.Client 7.8 的发现文档与客户端认证，不推导令牌端点；机器回源与用户交换使用同一工作负载注册。

## 安装

```bash
dotnet add package Leistd.ServiceClient.Refit
dotnet add package Leistd.ServiceClient.OAuth
dotnet add package Leistd.ServiceClient.AspNetCore
```

声明 Refit 接口的项目直接引用 `Refit` 18.2.1 或 18.x 的更高版本，以激活源生成器；接口为 public。`Leistd.ServiceClient.Refit` 提供 `AddRefitServiceClient`，并携带反射构建器 `Refit.Reflection` 和用于注册的 `Refit.HttpClientFactory.Reflection`。

## 注册

工作负载身份由宿主显式注册一次。机器端点和用户端点使用不同命名客户端：

```csharp
builder.Services.AddServiceAuthentication();
builder.Services.AddRefitServiceClient<IIdentityApi, IdentityOptions>("Identity")
    .AddClientCredentials();
builder.Services.AddRefitServiceClient<IBillingApi, BillingOptions>("Billing")
    .AddTokenExchange();
// 资源宿主传入实际的 Bearer 验证方案。Identity/Standalone 的 Cookie 不提供此证明。
builder.Services.AddUserAccessTokenAccessor("OpenIddict.Validation.AspNetCore");
```

客户端与认证入口统一先绑定配置，再应用可选委托 `configure`，并可用 `configSectionPath` 指定其他路径：`AddServiceClient` / `AddRefitServiceClient` 默认绑定 Leistd:ServiceClients:{serviceName}；`AddServiceAuthentication` 默认绑定 Leistd:ServiceAuth；`AddClientCredentials` 的默认路径由 builder.Name 派生为 Leistd:ServiceClients:{Name}；`AddTokenExchange` 派生为 Leistd:ServiceClients:{Name}:TokenExchange。认证选项的签发者在启动时验证；客户端凭据在取令牌时验证，可由启动后才推进的配置源（如宿主级设置）提供。两处消息都按实际路径报键。

重复调用的契约：

- 客户端按服务名区分，不同服务名可多次登记；同一服务名的相同登记（客户端接口、实现、选项类型与配置节都相同）重复调用不重复登记客户端与处理器，只追加 `configure`，返回同一命名客户端的构建器。同一服务名换用其他登记、或一个选项类型用于两个服务名时抛 `InvalidOperationException`——每个客户端一个具体选项类型。
- 服务名标识「下游服务的某个客户端」，按「服务+用途」命名（如 Identity 的系统目录客户端叫 IdentitySystems）；同一下游的多个客户端用 `configSectionPath` 共用 `Leistd:ServiceClients:<服务>`，裸服务名（如 Identity）留给该服务自己发布的客户端包，避免与它的默认服务名冲突。
- `AddServiceAuthentication` 只有一个工作负载身份：相同配置节重复调用幂等，换用另一配置节时抛出。
- 每个命名客户端只能安装一个认证处理器：同一方式、同一配置节重复调用幂等；换用另一方式或配置节时抛出。

访问令牌读取入口二选一，两者均注册 Singleton，不覆盖宿主实现；同时调用时首次登记的入口与方案生效：

| 入口 | 前提 |
| --- | --- |
| `AddUserAccessTokenAccessor(scheme)` | 请求携带 Bearer 头，指定 Bearer 方案认证成功 |
| `AddAuthenticatedUserAccessTokenAccessor(scheme)` | 宿主显式选择可信服务端会话或策略方案；指定方案认证成功 |

两者要求指定方案认证成功且主体至少有一个已认证身份，只读取票据保存的 `access_token`，不读取原始请求头。OpenIddict Validation 自动保存令牌；JwtBearer 需启用 SaveToken，OIDC 会话需由可信处理器验证并保存访问令牌。策略方案如何转发由宿主决定，组件不回退其他方案。

适配器在发送请求时读取 HttpContext，池化 handler 不捕获请求作用域。无请求、认证失败、未认证主体或无令牌时返回 null；取消照常传播。非 Web 宿主可实现 `IUserAccessTokenAccessor`，返回值必须是已验证用户访问令牌。

## 使用

### 请求与响应

服务客户端默认使用 System.Text.Json Web 约定，写 camelCase 字符串枚举，读取数字枚举和字符串形式的数字，`object` 类型的 JSON 值读取为 `JsonElement`。常用形态如下：

| 数据 | 声明 |
| --- | --- |
| JSON | `[Body] OrderDto dto` |
| URL 编码表单 | `[Body(BodySerializationMethod.UrlEncoded)]` |
| 文件上传 | `[Multipart]` + `StreamPart` / `ByteArrayPart` / `FileInfoPart` |
| Query | 方法参数，用 `[Query]` / `[AliasAs]` 调整命名 |
| 原始响应或文件下载 | `Task<HttpResponseMessage>` |

常规路径是裸载荷：本框架的服务成功时直出对象、失败时返回 RFC 9457 Problem Details。手写客户端使用：

```csharp
var response = await httpClient.GetAsync($"api/v1/orders/{id}");
var order = await response.ReadContentAsync<OrderDto>();
```

`ReadResultAsync<T>()` 仅用于被调方产出 `{code, message, data}` 信封的互操作路径；Refit 接口对应写成 `Task<Result<T>>`。两条路径的错误处理相同。

Refit 默认最多读取 16 MiB 的字符串或反序列化响应，流式 JSON 数组的单个元素、JSON Lines 的单行和 SSE 的单帧上限为 1 MiB。下载大文件时返回 `HttpResponseMessage` 或 `Stream`，由调用方控制读取时限和大小。返回 `HttpResponseMessage` 的方法不经错误工厂，读取流前必须调用 `EnsureRemoteSuccessAsync()`。

响应头到达后，Refit 自行缓冲和反序列化响应体的默认时限为 100 秒（`RefitSettings.ResponseBodyTimeout`）。到期抛出内含 `TimeoutException` 的 `TaskCanceledException`。调用方令牌未取消时，`ServiceClientFailureClassifier.Classify` 将它归为 `Timeout`。

`Task<ApiResponse<T>>` 与 `Task<IApiResponse<T>>` 遇到非成功响应不抛异常，用 `GetRemoteError()`（命名空间 `Leistd.ServiceClient.Refit.Responses`）取得与 `Task<T>` 抛出的相同的 `RemoteServiceException`：

<!-- no-compile: api 为返回 ApiResponse<T> 的 Refit 客户端 -->
```csharp
using var response = await api.CreateAsync(input, ct);
if (response.GetRemoteError() is { ErrorCode: "Order:Duplicated" } error)
{
    return Existing(error);
}
```

`response.Error` 同时保有 Refit 的 `ApiException`，`Content` 默认只保留响应原文的前 65,536 个字符（`RefitSettings.MaxExceptionContentLength`）。完整的远端错误在截断前解析，保存在 `InnerException` 中，通过 `GetRemoteError()` 读取。同名重载混用 `Task<T>` 与 `Task<ApiResponse<T>>` 时无法区分：前者照常抛出，后者的 `Error` 为空、只剩状态码，请改用不同的方法名。测试里手写的主处理器要给响应设置 `RequestMessage`，否则同样读不到。

默认 Refit 配置通过 `TransportExceptionFactory` 原样传递发送阶段的异常，保留标准管道的故障分类与 .NET 原生取消语义。全局异常处理中，远端故障映射为 502、不可达映射为 503、弹性管道超时映射为 504。`Task<ApiResponse<T>>` 的发送阶段遇到组件异常时也会直接抛出，不写入 Refit 的 `Error`；自定义配置请从 `ServiceClientRefitSettings.Create()` 开始，以保留此契约。

管道内处理器抛出的 `BusinessException`（如令牌交换要求重新认证的 `AuthenticationRequiredException`）是本服务对调用方的语义，标准管道不把它包成 `ServiceClientException`，`Task<T>`、`Task<ApiResponse<T>>` 与手写客户端都原样抛出，由全局异常处理生成响应，`AuthenticationRequiredException` 默认返回 401。宿主自加的处理器要表达上游或内部故障时，抛 `ServiceClientException` 及其派生类型。

远程错误映射为：

| 响应 | 结果 |
| --- | --- |
| 2xx 且 `code = 0` | 返回 `data` |
| 2xx 且 `code != 0` | 抛 `RemoteServiceException` |
| 非 2xx ProblemDetails | 还原 `code`、`detail`、`traceId` 和 `errors`。`errors` 认两种形状：Leistd 的数组 `[{field, detail, code}]`，与官方 `HttpValidationProblemDetails` 的字典 `{字段: [消息…]}`（`AddValidation()`、MVC 默认校验，键为属性名）；字典的每条消息各成一项 `ErrorItem`，`Code` 为空 |
| 非 2xx 数字信封 | 从 `errorCode` 还原稳定业务码；数字 `code` 是 HTTP 状态，不作为业务码 |
| 非 2xx 非 JSON | 保留最多 4096 字符的 `ResponseBody` |
| 网络、超时或反序列化失败 | 抛 `ServiceClientException`；调用方主动取消原样上抛 |

不要将远程状态直接当作本地业务结果；需要转换时捕获 `RemoteServiceException`，按 `RemoteStatusCode`、`ErrorCode` 和 `RemoteTraceId` 显式决策。
要把上游的业务拒绝原样交还本服务调用方（如代表用户转交写入）时，调用 `ToBusinessException(fallbackMessage)`：
只有带业务码的 4xx 才返回 `RemoteBusinessException`，它沿用上游的错误码、状态与公开说明 `Detail`（ProblemDetails 的 `detail`，只在带业务码时还原）；
其余情况返回 `null`，按依赖故障处理。
异常 `Message` 中的请求信息包括 HTTP 方法和去除查询串的请求地址。有路由模板时，显示服务地址和带占位符的模板，例如 `GET https://identity.example (route: /api/users/{id})`。
`AddRefitServiceClient` 自动提供模板。手写 `HttpClient` 可用 `request.Options.Set(ServiceClientRequestOptions.RouteTemplate, "/api/users/{id}")` 设置（键位于 `Leistd.ServiceClient.Http` 命名空间）。
传输失败且有模板时，外层消息只记录请求信息和失败提示，原始异常通过 `InnerException` 访问。
远端响应的异常消息还包含状态码、错误码与远端 traceId，用于诊断。响应原文通过 `ResponseBody` 访问，远端公开说明通过 `Detail` 访问，读取或反序列化失败的原因通过 `InnerException` 访问。
API 边界的默认响应：未处理的远端拒绝及无效或提前中断的响应返回 502（不透传上游状态或消息），本地配置及未分类故障返回 500，连接不可达返回 503，等待超时返回 504。
宿主知道某个上游的稳定契约时，可用 `MapException<RemoteServiceException>` 显式分类。

发送阶段的超时由宿主在返回的 `IHttpClientBuilder` 上叠加的弹性管道负责（如 `AddStandardResilienceHandler()`，只加一个）；其超时被包装为 `FailureKind = Timeout` 的 `ServiceClientException`，API 边界返回 504。
组件不设置 `HttpClient.Timeout`（.NET 默认 100 秒作外层兜底），它到期时抛出的 `TaskCanceledException` 不被包装。调整兜底时长用 `ConfigureHttpClient`，并保持它大于弹性管道的总超时。

### 身份与调用管道

```text
业务代码 → 传输故障分类 → 关联标识 → 机器认证或用户交换 → 网络
```

关联标识经追踪组件透传，未注册时直通；`ForwardCorrelationId` 为 `false` 的客户端也直通。
W3C `traceparent` 由 .NET 运行时传播，不受该项影响，需要关闭时用官方 `DistributedContextPropagator`。
Core 不转发用户或租户请求头；下游从已验证 JWT 的主体读取用户与租户。

机器模式只代表 client credentials 的工作负载，不恢复自然人身份。用户模式通过 `IUserAccessTokenAccessor` 获取当前请求的访问令牌作为 subject；
ASP.NET Core 宿主按上面的注册契约选择证明来源；仅有 Cookie 或后台用户身份不能提供访问令牌证明。
没有令牌或请求预设 Authorization 时拒绝调用，不回退为机器身份。授权关系与目标 audience/scope 由签发方策略决定，下游仍按本地权限判定。

用户交换目标通过命名客户端的 Audience、Scope 指定。输出主体、声明与令牌有效期由身份服务决定；组件提交用户访问令牌作为 subject，不从环境用户或租户构造证明。

### 缓存与故障

组件默认关闭官方客户端令牌存储。令牌使用 `IMemoryCache` 按官方客户端返回的到期时间缓存在本进程。机器令牌在过半寿命后的首次调用续取，不可达时回落至到期前 60 秒，按键每 30 秒重试、记 Warning；用户交换令牌提前 10 秒失效，不提前续取或回落。
同一实例内同键的并发抓取合并为一次。缓存键含签发方、工作负载、命名客户端、目标范围及完整 subject 令牌的 SHA-256 摘要。

机器令牌过半续取时，有未到可用截止的旧令牌则单次最多等待 1 秒；超时先返回旧令牌并设 30 秒节流，原回源继续。续取成功替换令牌，明确拒绝或 401 清除旧令牌；等待期间已清除或到达可用截止的令牌不能回填。每个调用方可单独取消等待，共享回源不随调用方取消（结果写入缓存供并发与后续调用复用），继续受 OpenIddict 客户端时限约束。无旧令牌及 Token Exchange 沿用正常等待，该预算不是整条 HTTP 调用链的上限。

发现文档、JWKS 与令牌请求按 Microsoft.Extensions.Http.Resilience 的 `HttpRetryStrategyOptions` 默认值重试：响应状态为 408、429 或 ≥500 时重试，传输异常按该默认判据处理（最多 3 次，指数退避加抖动，遵守 `Retry-After`）；404 等其余 4xx 只发一次。

401 清除对应的进程内令牌，下次调用重新获取。组件不自动重放业务请求，调用方按幂等性决定重试。
令牌端点的真实失败响应使用 `RemoteServiceException`（`RemoteFailure`，默认 502），保留真实状态、OAuth 错误码及 `IsOAuthError` 来源。Token Exchange 被以 `invalid_grant` 拒绝时改抛 `AuthenticationRequiredException`（默认 401），原 `RemoteServiceException` 作为内层异常，OAuth 诊断从中读取。这是组件对 `invalid_grant` 的约定：按 RFC 6749 与 OpenIddict 的用法，它表示签发方不再接受该用户凭据（会话结束、令牌过期或撤销、用户停用），重试和换上游都无效，只能重新认证。签发方若把调用方配置问题（如授权方不匹配）也答成 `invalid_grant`，同样会被当作需要重新认证，应在签发方把这类拒绝改用 `invalid_target`、`unauthorized_client` 等代码。令牌响应守卫对该错误只记 Information；其余失败按最终结果分级，`IsUnavailable` 判为暂时故障的（含传输不可达、超时）记 Warning，`invalid_client`、`invalid_scope`、404 等记 Error。守卫事件随宿主日志作用域带出外层的 ActionId、HttpMethod、Uri 等字段，它们描述触发取令牌的业务请求，不是令牌端点；业务请求转成 401 后由全局异常处理按 4xx 另记一条。传输失败归 `Unavailable` / `Timeout`（503 / 504），无效响应归 `InvalidResponse`（502）。
`ServiceClientFailureClassifier.IsUnavailable` 统一判断依赖暂不可达：传输不可达或超时、HTTP 408/429/5xx；真实 OAuth 错误优先，只有 `server_error` / `temporarily_unavailable` 属暂时故障。业务接口错误码不按 OAuth 解释。明确拒绝立即丢弃旧令牌；主动取消照常传播。

官方客户端在响应解析失败、非成功状态码且没有 OAuth error、成功状态码却取不出响应时一律拒绝为 `server_error`，7.x 还会把调用方取消当成 JSON 不合法；7.8 起官方默认也不再记录响应原文。
组件在发现文档、JWKS 和令牌响应上排在官方处理器之前接手这几步：取消照常传播，其余失败转换为组件异常并保留实际 HTTP 状态与 OAuth 错误来源，日志只记录状态码、Content-Type 与长度。
官方客户端 7.x 发送请求时还会把调用方主动取消记成网络故障（Error 日志）并拒绝为 `server_error`。组件替换这几类请求的官方发送处理器：
调用方令牌已取消时取消照常传播，不记 Error；调用方令牌有效时的连接失败与超时仍记事件 6182 Error，并传播原始传输异常，由组件统一分类。
保护作用于同一宿主内经 OpenIddict.Client 发出的发现、JWKS 与令牌请求，不含用户信息、内省、撤销等端点。

## 第三方接入

第三方接口同样经 `AddServiceClient` 注册，认证、重试与日志在返回的构建器上按对方契约组合：

```csharp
builder.Services
    .AddServiceClient<IIdentityCheckApi, IdentityCheckApiClient, IdentityCheckOptions>(
        "IdentityCheck", options => options.ForwardCorrelationId = false)
    // 先挂、在外层：总超时包住取凭据，每次重试都重新经过认证处理器
    .AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods())
    .AddHttpMessageHandler<IdentityCheckAuthHandler>();
builder.Services.AddTransient<IdentityCheckAuthHandler>();
```

| 话题 | 做法 |
| --- | --- |
| 认证 | Basic、API Key、先换令牌等由宿主自写 `DelegatingHandler`，注册为 Transient 后追加到构建器；同一客户端不再叠加 `AddClientCredentials` / `AddTokenExchange` |
| 按租户凭据 | 处理器在发送时按 `ICurrentTenant` 取当前租户的凭据，没有当前租户时直接失败，不回退宿主凭据；凭据缓存按租户分键并随轮换失效。不按租户建命名客户端：注册是静态的，跟不上运行期新增的租户 |
| 重试与超时 | 一个客户端只挂一个弹性管道，先于认证处理器挂载：在外层时总超时才包住取凭据，每次重试也重新签名；非幂等写请求关闭不安全方法的重试（如上例）。超时后写入结果不确定，靠对方的查询接口或回调确认，不重放写请求 |
| 异常 | 适配器捕获 `RemoteServiceException`，按 `RemoteStatusCode` 和必要时解析的 `ResponseBody` 转成项目自己的异常或结果，不让它作为未处理异常冒出；`ResponseBody` 可能含个人信息，记录前先脱敏 |
| 成功状态下的业务失败 | `ReadContentAsync<T>()` 之后由适配器按对方语义判断；`MapException` 只作用于异常 |
| 请求地址与日志 | .NET 9 起 `IHttpClientFactory` 默认日志已脱敏查询串，不要开启 AppContext 开关 `System.Net.Http.DisableUriRedaction`；路径段含个人信息时，用 Microsoft.Extensions.Http.Diagnostics 的 `AddExtendedHttpClientLogging` 配合路径脱敏，或对该客户端 `RemoveAllLoggers()` 后由适配器记录脱敏字段；不为第三方开启请求或响应正文日志 |
| 关联标识 | 对方不接收本系统的关联标识时设 `ForwardCorrelationId = false` |
| 指标 | 组件不另出指标。.NET 内置的 System.Net.Http 指标（如 `http.client.request.duration`，维度含 `server.address`、`http.response.status_code`、`error.type`）按 `server.address` 区分对方，弹性管道另出重试、超时与熔断指标；余额不足、认证失败等业务类别由适配器用 `IMeterFactory` 自建计数器 |

## 接口参考

| 入口或契约 | 作用 |
| --- | --- |
| `AddServiceAuthentication` | 全局工作负载注册 |
| `AddClientCredentials` | 命名客户端机器认证 |
| `AddTokenExchange` | 命名客户端用户委托 |
| `AddUserAccessTokenAccessor` | 当前请求的 Bearer 证明适配 |
| `AddAuthenticatedUserAccessTokenAccessor` | 指定可信认证票据的访问令牌适配 |
| `IUserAccessTokenAccessor.GetAccessTokenAsync` | 非 Web 宿主的证明来源接缝 |
| `AddServiceClient(serviceName, configure?, configSectionPath?)` / `AddServiceClientPipeline` | 手写客户端与标准管道 |
| `AddRefitServiceClient(serviceName, configure?, configSectionPath?, settings?)` | Refit 客户端、序列化与统一远端异常 |
| `ReadContentAsync` / `ReadResultAsync` / `EnsureRemoteSuccessAsync` | 裸载荷、信封互操作与错误读取 |

## 配置项

| 配置节 | 属性 | 说明 |
| --- | --- | --- |
| Leistd:ServiceAuth | Authority、ClientId、ClientSecret | 绝对签发者 URI（启动必填）、工作负载 ID、密钥（取令牌时必填）；按 `IOptionsMonitor` 读取，配置变化后下一次取令牌即用新值 |
| Leistd:ServiceClients:{Name} | BaseAddress | 可由宿主通过 HttpClient 构建器设置；每次新建客户端读当前值，配置变化后新建的客户端即用新地址；没有地址时调用失败 |
| Leistd:ServiceClients:{Name} | ForwardCorrelationId | 是否向该服务转发关联标识，默认 `true`；首次读取后固定（`IOptions`），配置重载不生效 |
| Leistd:ServiceClients:{Name} | Scope | 机器范围（空格分隔） |
| Leistd:ServiceClients:{Name}:TokenExchange | Audience、Scope | 用户委托目标，两者必填 |

```json
{
  "Leistd": {
    "ServiceAuth": { "Authority": "https://login.example.com/", "ClientId": "orders-api" },
    "ServiceClients": {
      "Identity": { "BaseAddress": "https://login.example.com/", "Scope": "identity-api" },
      "Billing": { "BaseAddress": "https://billing.example.com/", "TokenExchange": { "Audience": "billing-api", "Scope": "billing-api" } }
    }
  }
}
```

## 注意事项

- ClientSecret 由密钥管理、环境变量或机密设置提供，不进入源码或已提交配置；放在哪个配置源由宿主决定。
- 运行期换凭据：缓存键含签发者与 ClientId，换 ClientId 后立即取新令牌；只换密钥时已缓存的令牌用到过期为止。
  被类型化客户端以外的单例长期持有的 `HttpClient` 不会跟上新的基址。
- 用户委托必须提供已验证的用户访问令牌，仅有会话身份不足以构成证明。
- 机器范围按命名客户端配置，令牌端点由签发者发现文档提供。
- 机器认证不自动传递环境租户；租户业务端点以路由或请求参数显式接收租户，并自行校验调用权限与租户有效性。
- `AddServiceAuthentication` 设置官方 OpenIddict.Client 的全局 `DisableTokenStorage`，同一宿主的交互式登录也会关闭 state 令牌存储。
  需要存储的宿主在所有组件注册之后调用 `services.Configure<OpenIddict.Client.OpenIddictClientOptions>(options => options.DisableTokenStorage = false)`，并接入官方 Core、令牌存储及交互式客户端所需的证书和宿主集成。
- 身份服务仍是交换与新机器令牌获取的依赖；热缓存可用不代表新令牌能获取成功。

## 相关

- [链路追踪](./tracing.md)
- [当前用户与身份信息](./security.md)
- [多租户](./multi-tenancy.md)
- [统一 API 响应](./response.md)
- [业务异常与全局异常处理](./exception-handling.md)
- [官方 Geonosis Token Exchange 示例](https://github.com/openiddict/openiddict-samples/tree/dev/samples/Geonosis)
