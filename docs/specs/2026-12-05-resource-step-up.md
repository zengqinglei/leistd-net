---
status: 进行中
---

# 资源服务二次验证（step-up）

## 1. 需求

来源：下游业务线二总协调的跨仓方案（step-up-challenge-20261204），框架评估的七处改写对方已全部同意。资源服务形态目前没有二次验证；下游 CRM、Foundation 各自实现了一套，存在三个问题：状态过时、先要重新登录才能做二次验证、整页跳转会丢失页面状态。

原则：
- 是否需要二次验证由服务端判定，前端不预检。
- 判定在授权阶段完成，业务代码还未执行，前端可以安全地自动重发。
- 凭证只在认证中心输入；资源服务的页面用小窗打开认证中心完成验证。

### 验收（Given/When/Then）

1. Given 端点标注 `[RequireStepUp]`，会话的 `acr` 等于配置的多因素值，且 `auth_time` 在窗口内，When 调用，Then 放行。
2. Given 同一端点、会话不是多因素或已超出窗口，When 浏览器会话调用，Then 返回 403 ProblemDetails，码为 `Security:StepUpRequired`，业务代码未执行；When 用 Bearer 调用，Then 返回 401，带 `WWW-Authenticate: Bearer error="insufficient_user_authentication", acr_values="…", max_age=…`（RFC 9470）。
3. Given `RequireFactor=false`、本人没有第二因子，When 调用，Then 放行（无因子豁免）；`RequireFactor=true` 时不豁免。
4. Given 认证中心有有效会话、本人有可用的第二因子，When 授权请求带多因素 `acr_values` 与超期的正数 `max_age`，Then 只要求第二因子，不要求重新登录；通过后签发的令牌 `acr` 为多因素、`auth_time` 为此刻。`prompt=login`、`max_age=0` 仍按现状要求重新登录并取得本次请求的证明。
8. Given 端点同时要求某项权限与 step-up、用户缺这项权限，Then 按原规则回 403，不发 step-up 挑战；只标 `[RequireStepUp]` 的端点对匿名请求仍按未登录质询。
9. Given 小窗里认证中心的当前用户与资源服务会话的用户不同，Then 回调不签入，原会话不变，发起页不重发。
5. Given 本人没有可用的第二因子（按登录第二步的方式解析器判定），When 带多因素 `acr_values` 授权，Then 进入两步验证设置页（不限于组织强制的受限会话）；启用验证器或登记通行密钥成功后，当前会话原地升级为多因素（不改 `auth_time`），整页回到授权请求：没有 `max_age` 时直接签发多因素令牌；带正数 `max_age` 且会话的认证时间已超期时，再走一次第二因子验证（与下游方案验收 1 的「开通后验证」一致）。有会话但需登记或升阶的静默请求回 `interaction_required`，没有会话的回 `login_required`。
6. Given 资源服务前端调用 step-up 端点得到 `Security:StepUpRequired`，When 用户在对话框点「验证」，Then 弹出小窗完成验证并自动关闭，原请求自动重发成功，页面与表单状态不丢失；小窗被拦截时退回整页跳转。
7. Given 资源服务 A 以令牌交换调用资源服务 B 的 step-up 端点，Then 交换出的令牌带上原令牌的 `acr`、`auth_time`，判定结果与直接调用一致；工作区令牌（含已预热的工作区缓存）在小窗升阶后的首次重发即带上新声明。

## 2. 方案

### 2.1 框架（`Leistd.Security.AspNetCore`，`StepUp/`）

- `StepUpOptions`（配置节 `Leistd:Security:StepUp`）：
  - `Acr`：多因素的 `acr` 值，默认 `"mfa"`，可配置，不内置业务前缀；
  - `MaxAge`：默认 15 分钟；
  - `Enabled`：默认 true。
- `StepUpRequirement(bool RequireFactor)`：
  - `[RequireStepUp(RequireFactor = …)]` 继承 `AuthorizeAttribute` 并实现 `IAuthorizationRequirementData`：单独标注也要求已登录，与其他 `[Authorize(Policy = …)]` 叠加时各要求同时生效，不需要逐个注册策略；
  - Minimal API 的 `.RequireStepUp(requireFactor)` 以同一个特性作为授权元数据。
- 统一处理器 `StepUpAuthorizationHandler`，按顺序判定：
  1. 策略关闭时放行；
  2. `acr == Acr` 且 `now - auth_time <= MaxAge` 时放行，时间取自 `TimeProvider`。`StepUpPolicy` 构造时把窗口向上取到整秒，资源判定、OIDC `max_age` 与 RFC 9470 头都用这一个值（ASP.NET Core 序列化 `max_age` 时向下取整）；
  3. `!RequireFactor` 且 `ISecondFactorStatus.HasSecondFactorAsync(user)` 为 false 时放行；
  4. 否则保留要求为未满足，**不调用 `Fail`**（显式失败会让评估结果丢掉其余未满足的要求），把挑战参数 `StepUpChallenge(ErrorCode, Acr, MaxAge)` 存进当前请求。
- 端口：
  - `IStepUpPolicyProvider.GetAsync(ct)` 返回 `StepUpPolicy(Enabled, MaxAge)`。默认实现读 `IOptionsMonitor<StepUpOptions>`；需要按租户取值的宿主自行实现（例如读 Identity 共享设置），框架不依赖 Settings。
  - `ISecondFactorStatus.HasSecondFactorAsync(ClaimsPrincipal, ct)`：默认实现返回 true，即不豁免。
- 回应零件：
  - `HttpContext.FindStepUpChallenge(PolicyAuthorizationResult)`：只有被拒、且未满足的要求全部是 step-up 时才返回挑战参数，缺权限、成员拒绝、未登录都返回 null，按原规则回应；
  - `HttpContext.ChallengeStepUpAsync(StepUpChallenge)` 写出 RFC 9470 的 401 与 `WWW-Authenticate`。
- 框架不接管 `IAuthorizationMiddlewareResultHandler`（宿主只能有一个），由宿主的结果处理器按调用方式二选一。
- 码：`SecurityErrorCodes.StepUpRequired = "Security:StepUpRequired"`（`Leistd.Security.Core`），按框架码的「组件:名」约定命名，下游方案里写的 `Auth:` 前缀以此为准。Security 包不依赖本地化，译文由宿主资源提供（模板已带）。
- 注册：`AddStepUp(configure?)` 登记 Options（含启动校验）、处理器和两个端口的默认实现（`TryAdd`）。

### 2.2 模板认证中心形态（OpenIddictServer / LocalIdentity）

- **会话记录多因素**：以下情形签发的会话写入 `amr=mfa`：完成登录第二步、通行密钥登录、step-up 通过、在设置页启用验证器或登记通行密钥。记住设备跳过第二步的会话不写。
- **认证声明只维护一份签发规则**：
  - 主体装配的公共逻辑统一复制 `acr`、`amr`、`auth_time`，覆盖普通授权码、刷新、令牌交换、工作区签发和已有 `home_sub` 的各条路径；
  - 会话带 `amr=mfa` 时签 `acr = StepUpOptions.Acr`（认证中心与资源服务配置同一个值，下游为 `urn:abroker:loa:2`）；
  - 去向为访问令牌与 id_token；`amr` 签成字符串数组，`auth_time` 签成整数秒；
  - 刷新与交换保留源凭据的 `acr`、`auth_time`（令牌来源带 `acr` 时原样保留，不按当前配置重写），令牌交换不再剥离 `auth_time`。
- **授权端点**：保留现有分支顺序。
  1. 先处理无会话，以及 `prompt=login`、`max_age=0` 的重新认证证明（不变）。
  2. 再对有效会话判定 step-up：请求的 `acr_values`（按空格分隔）含多因素值时，会话为多因素且满足 `max_age` 则照常签发；否则按登录第二步的方式解析器判定：有可用方式的进 `/auth/step-up?returnUrl=`；没有方式且没有拒绝原因的进 `/auth/two-factor-setup?returnUrl=`；有拒绝原因的按现有登录的拒绝处理。
  3. 正数 `max_age` 超期时，含多因素 `acr_values` 的请求走第二因子，其余请求走现有的重新认证分支。
  4. 静默请求：缺登录回 `login_required`；已有会话、但需要登记或升阶的回 `interaction_required`。
- **`/auth/step-up`**：
  - 端点 `POST /api/v1/auth/step-up`（含取可用方式、通行密钥选项、发邮件码的端点）只接受第二因子，方式与登录第二步一致；
  - 只认会话 Cookie（升级的是这枚 Cookie 的会话）；带 Authorization 头的请求不升级 Cookie；
  - 失败计入登录锁定；
  - 成功后在同一会话上原地升级服务端票据（同一 Cookie、同一会话、同一期限），`auth_time` 为此刻并写入 `amr=mfa`；不用 `ReissueAsync`：换发会让浏览器手里的 Cookie 立即失效，进行中的请求会变成 401；成功时重置失败计数，与登录成功一致；
  - 前端页面复用登录第二步的组件。
- **设置页**：
  - 守卫在组织强制的受限会话之外，也放行由当前缓存授权请求发起的登记（`returnUrl` 指向 `/connect/authorize`）；
  - 启用验证器或登记通行密钥的成功端点把当前会话原地升级为多因素（保留 `auth_time`，受限会话「设置后保持登录时间」的既有行为不变），前端整页回到 `returnUrl`；非组织强制进入时，页面文案不说「组织要求」。
- **无因子豁免端点**：
  - 只认机器主体的 `GET /api/v1/internal/users/{tenant}/{userId}/second-factor`，沿用现有机器端点的租户契约；
  - 口径复用登录第二步的方式解析器：没有可用方式、且没有拒绝原因时，才算「无因子」（可豁免、进登记页）；有拒绝原因（例如只开了邮件因子而发码不可用）时，按现有登录的拒绝处理，不豁免、不进登记。
- **`display=popup`**：透传，不做紧凑版页面。

### 2.3 模板资源形态（RemoteTokenAuth；浏览器部分限 ResourceBrowserSession）

- **登录入口**：`GET /api/v1/auth/login?stepUp=true&returnUrl=`
  - 要求已有资源会话，把原主体的 `sub` 与租户写进受保护的 OIDC state（`AuthenticationProperties.Items`）；
  - 按 `IStepUpPolicyProvider` 与 `StepUpOptions.Acr` 设置本次挑战的 `OpenIdConnectChallengeProperties.MaxAge`，`acr_values` 在 `OnRedirectToIdentityProvider` 里写入；
  - `OnTokenValidated` 比对回调主体：不一致时拒绝签入，原会话不变，回调页不通知发起页；
  - 会话主体照旧按访问令牌的声明构建，自然带上 `acr`、`auth_time`。
- **工作区**：工作区票据缓存键纳入当前源访问令牌的摘要，升阶后首次重发即换新令牌。工作区由 `X-Workspace` 指定，小窗只重建本人会话，不需要传工作区。
- **按租户策略的边界**：模板用默认的 Options 策略，全局一个窗口。宿主若在工作区形态下实现按租户的 `IStepUpPolicyProvider`，小窗的登录入口运行在本人会话的租户上，可能与工作区租户的窗口不同。这种情况由宿主在登录入口按工作区解析租户（写进 `auth.md`），模板不内置。（方案复审二第 1 条：模板默认不会出现窗口不一致，按「不过度设计」不做。）
- **结果处理器**：`ApiAuthorizationResultHandler` 加一个分支，`FindStepUpChallenge` 不为 null 时：
  - 带 Authorization 头的调用 `ChallengeStepUpAsync`；
  - 否则抛 `BusinessException(Security:StepUpRequired)`，异常映射为 403；
  - 其余拒绝按原规则处理；只差二次验证时不补记失败的操作记录（不是越权，重发后会成功）。
- **无因子豁免**：资源服务经现有 Identity 机器客户端实现 `ISecondFactorStatus`。按 `{tenant}/{userId}` 查询；令牌带 `home_sub` 时按宿主账号查询，不按本服务是否启用工作区裁剪（纯 Bearer 下游也会收到上游交换来的工作区令牌）；机器主体没有用户标识，不查询、不豁免；查询失败照常抛出，不当作豁免。
- **示例端点**：资源形态的成员角色分配端点标注 `[RequireStepUp]`（`RequireFactor=false`）。
- **前端**（ResourceBrowserSession）：
  - `http-error-interceptor` 识别 `Security:StepUpRequired`，交给 `StepUpService`；并发请求共用同一次验证，完成后各自重发一次，重发仍被拒时把错误交回调用方，取消时原错误照常抛出；
  - 对话框文案为「确认是你本人」。点「验证」时在同一次点击里调用 `window.open('/api/v1/auth/login?stepUp=true&popup=true&returnUrl=/auth/step-up-complete', …, 'popup')`，登录入口据 `popup` 向认证中心传 `display=popup`；
  - 回调页 `/auth/step-up-complete` 经 `BroadcastChannel` 通知后关闭自己；
  - `window.open` 返回 null 时退回整页跳转：returnUrl 为当前页，原请求由用户重做；
  - 对话框保留「重新打开 / 取消」。
- **纯 Bearer 资源服务**：只有授权判定与 RFC 9470 挑战，没有登录入口和前端部分。

### 2.4 文档

- 模板 `auth.md`：资源形态的 step-up（替换「模板没有内置」）；认证中心的 `acr_values` 与访问令牌声明。
- 框架 `security.md`：StepUp 一节。

### 不做

- 模板不内置按租户读共享设置的策略实现：默认读 Options，按租户的做法写进文档。
- 不做紧凑版认证页面；资源服务页面内不收凭证。

## 3. 计划

1. 本规格送 Codex 审方案，通过后实施。方案审查一轮「不通过」的五条阻塞（登记入口、工作区与交换的声明、授权组合与挑战判定、小窗换账号、豁免的作用域与口径）已写进 §1、§2。
2. 框架 2.1 与单元测试（覆盖处理器各分支、特性与 Minimal API 两种标注、Bearer 挑战头）。
3. 模板认证中心 2.2 与集成测试（授权端点的 `acr_values` 各分支与分支顺序、step-up 端点换发会话、设置页登记后换发、令牌声明去向、交换与工作区路径带声明、豁免端点）。
4. 模板资源形态 2.3 与测试（结果处理器只在纯 step-up 时挑战、登录入口比对主体、工作区缓存键）；前端单测（拦截器、并发共用、BroadcastChannel、兜底）。
5. OIDC 跨服务端到端脚本加场景：Bearer 401 挑战头、浏览器会话 403、带 `acr_values` 的授权只要第二因子。小窗交互在本机生成 Identity+资源一对、用有头浏览器验证，用完即关。
6. 文档同步，送 Codex 审代码，开 PR，合并后回执版本（框架 2.1.0-beta.N）。

## 4. 验证

（实施后填写）
