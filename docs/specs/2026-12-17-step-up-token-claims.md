# 资源服务二次验证改按令牌声明本地判定，不再运行时回查认证中心

状态：已完成（方案审查一轮「不通过」的阻塞项已并入 §1.4、§3；实施审查通过） · 风险档：中 · 关联：本分支 PR

来源：下游反馈 D-3（2026-12-17，用户同意转框架定方案）。资源服务首次保存服务连接密钥时，管理员没有第二因子、认证中心已关闭「敏感操作二次验证」，仍被要求二次验证并被带去绑定因子。

## 1. 需求

### 1.1 现状与根因

资源服务判定 `[RequireStepUp]` 时，有两处要在运行时回查认证中心，而回查用的正是 `Leistd:ServiceClients:Identity` 的机器凭据：

- 无因子豁免：`IdentitySecondFactorStatus` 调 `GET /internal/v1/users/{tenant}/{userId}/second-factor`，失败时按「有因子」处理（不豁免）；
- 开关与有效期：`SharedStepUpPolicyProvider` 经共享设置读 `/internal/v1/shared-settings/{tenant}`，没有可用旧值时按「开启、5 分钟」。

服务连接本身就是敏感设置，写入要过二次验证。凭据未配置（或配错）时两处都取严，没有因子的管理员被要求先绑因子，形成「要存凭据先得绑因子」的循环。两处取严是有意的安全兜底（不放松），问题在于判定依赖了一条可能不存在的链路。

### 1.2 业界做法

- RFC 9470（OAuth 2.0 Step-Up Authentication Challenge）：资源服务只看访问令牌里的 `acr`、`auth_time`，不满足时把 `acr_values`、`max_age` 写进挑战交给客户端；如何满足由授权服务器决定。资源服务不回查用户的因子登记情况。
- Microsoft Entra 的认证上下文（authentication context）：策略在授权服务器上评估，满足的上下文以 `acrs` 声明写进令牌，资源服务只读声明。
- 两者都是资源端检查令牌里的认证证据、不满足时挑战；RFC 9470 §6 也允许令牌内省，并不强制纯本地判定。因子登记状态与租户策略快照写进令牌是本模板自己的约定，借的是同一思路：签发时写进令牌、资源服务本地判定，代价是令牌有效期内的变更延迟生效。

### 1.3 验收

- Given 认证中心为本人签发访问令牌（授权码、刷新、令牌交换、工作区令牌），Then 令牌带：
  - `has_second_factor`（布尔）：签发此刻本人（工作区令牌按 `home_sub` 的宿主账号）有没有可用的第二因子，口径与登录第二步的方式解析器一致（与现有 `/second-factor` 端点同一判定）；
  - `step_up_enabled`（布尔）、`step_up_max_age`（整数秒）：签发令牌所属租户（工作区令牌取工作区租户，宿主令牌取 `host`）的「敏感操作二次验证」开关与有效期。
  - 去向只有访问令牌，不进 id_token。刷新与交换按签发此刻重新计算，不沿用源令牌（与 `acr`/`auth_time` 不同：那两项描述的是认证事件，这三项描述的是当前状态）。
- Given 资源服务收到带上述声明的令牌，When 判定 `[RequireStepUp]` 或敏感设置写入，Then 只读声明，不调用认证中心。
- Given 资源服务形态、服务连接凭据未配置、本人没有第二因子，When 首次保存服务连接密钥，Then 204（D-3 的复现场景，新回归用例）。
- Given 认证中心关闭开关，When 本人刷新令牌后写敏感设置，Then 放行；关闭前签发的令牌最长在访问令牌有效期（默认 10 分钟）内仍按开启判定。绑定或去掉因子同样在下一枚令牌生效。
- Given 令牌没有这些声明（非本模板签发方，或升级前签发的旧令牌），Then 取严：视为有因子（不豁免）、开启、5 分钟。
- Given 机器主体（客户端凭据令牌），Then 不签这三项，按上一条取严，由其余授权要求照原规则拒绝（与现状一致）。
- Given 浏览器会话被拒（403 `Security:StepUpRequired`），Then ProblemDetails 带 `maxAge`（整秒，即本次判定用的有效期）；前端发起二次验证时把它带给登录入口，登录入口校验一次（1–3600 秒，非法时取 5 分钟）后作为 OIDC `max_age`，不再按 `workspace` 参数解析租户读策略。与 Bearer 调用方收到的 RFC 9470 挑战头同源同值。

### 1.4 删除

- 资源服务：`IdentitySecondFactorStatus`、`IIdentitySecondFactorsApi` 及其命名客户端；`SharedStepUpPolicyProvider`、`IdentitySharedSettings(+Options)` 与共享设置客户端注册；登录入口的工作区目录查询与租户切换；测试替身 `StubIdentitySecondFactorsApi`、`IdentitySharedSettingsStub`。
- 认证中心：`InternalUserSecondFactorController` 与按（租户, 用户）查询的应用服务入口（`ConnectController` 授权阶段的登录分流仍用 `HasSecondFactorAsync`，保留；签发与分流合并同一查询实现）；两项设置的 `IsShared` 与 `/internal/v1/shared-settings` 映射——模板内不再有消费方。共享设置是框架能力，组件与文档保留，模板不再演示。
- `Leistd.Settings.ServiceClient` 包引用（Infrastructure.csproj、Directory.Packages.props）；`template.json` 中对应文件的裁剪规则。
- 文档：`deploy/configuration.md`、`standards/auth.md`、`standards/settings.md` 中二次验证读共享设置与第二因子查询的描述，其他机器客户端配置保留。

### 1.5 不做

- 不改框架公共 API：`IStepUpPolicyProvider`、`ISecondFactorStatus` 维持现签名，模板以读当前请求主体声明的实现替换默认实现。框架只改 XML 注释与 `framework/docs/components/security.md` 的替换说明（「按认证中心签发的声明判定」为推荐做法；删去「查询失败应抛出」，与模板现状矛盾）。
- 不做三态与「首次设置豁免」（候选 a）：特判一条设置，换个凭据场景还会再出现。
- 不只补文档（候选 b）：循环依赖仍在。
- 不为声明延迟生效加失效通知：有效期 10 分钟，与租户停用只靠令牌过期传播是同一边界。
- 本地身份形态不受影响：它本地判定，不签也不读这三项。

## 2. 设计

### 2.1 签发（认证中心）

- 新增 `StepUpStateClaims.ApplyAsync(target, ct)`，只在令牌端点三处签发点调用：换码与刷新共用的一处、工作区交换、普通交换；授权码阶段不写（避免重复查库），客户端凭据路径不调用。
- 租户与用户从 `target` 解析：策略取目标主体的租户（工作区令牌即工作区租户，宿主为 `host`）；因子有 `home_sub` 时按 `host` + `home_sub`，否则按目标租户 + `sub`。在目标租户作用域、独立工作单元里查询（工作区主体由工厂重建后原作用域已结束）。
- 三项显式只进访问令牌；刷新与交换重算状态、沿用认证事件，跨越设置变更的两枚令牌判定可以不同，「与直接调用一致」限定在相同状态下。
- 因子：复用现有判定口径（`RequiresSecondStep || Refusal is not null` 视为有因子）。
- 策略：读本租户 `Security.RecentVerification.Enabled`、`WindowMinutes`（`ISettingProvider`，工作区令牌在工作区租户作用域内读），有效期换成秒。
- 声明名定义在模板一处常量（认证中心与资源服务共用，同在 `Application` 或 `Domain.Shared` 的认证常量里），不做部署配置。

### 2.2 判定（资源服务）

- `TokenClaimsStepUpPolicyProvider : IStepUpPolicyProvider`：经 `IHttpContextAccessor` 读当前主体的 `step_up_enabled`、`step_up_max_age`；缺失或越界（不在 60–3600 秒）时按开启、5 分钟。
- `TokenClaimsSecondFactorStatus : ISecondFactorStatus`：读传入主体的 `has_second_factor`；缺失按 true。
- 两者无外部依赖，注册为单例替换框架默认。
- 工作区请求的当前主体是工作区令牌主体，自然取工作区租户的策略；资源服务 A→B 的令牌交换由认证中心重算，B 的判定与直接调用一致。
- 浏览器会话：`ApiAuthorizationResultHandler` 在 403 ProblemDetails 的扩展里加 `maxAge`；前端 `StepUpService` 由拦截器拿到它，新标签页与整页回退的登录地址带 `maxAge`（替换现在的 `workspace`）。

### 2.3 文档

- 模板 `auth.md`「资源服务的二次验证」：无因子豁免与开关改为读令牌声明、延迟生效边界、无声明时取严；删去机器客户端查询与共享设置读取的描述。读取成本闸门按棘轮：改写同段，不净增。
- 框架 `security.md` 替换表两行与 `StepUpPolicy.cs` 的 XML 注释。

## 3. 计划

1. 本规格送 Codex 审方案，通过后实施。
2. 认证中心签发 + 资源服务判定 + 删除项 + 前端 `maxAge` 传递，一次实现。
3. 测试：
   - 认证中心：换码/刷新、工作区交换、普通交换带三项声明（JSON 类型核对，工作区按 `home_sub` 与工作区租户，工作区令牌再普通交换），客户端凭据与 id_token 不带；因子状态变化的断言从 `StepUpTests` 旧端点用例迁到签发测试，删除旧端点专属断言；`ComponentEndpointAuthenticationTests` 移除共享设置路径；
   - 资源服务：`ResourceStepUpTests` 改为测试令牌里放声明；D-3 回归两条（开关开启 + 无因子 → 204；开关关闭 + 有因子 → 204）；缺声明取严；`AuthenticationModeTests`、`ProjectWebApplicationFactory`、`ResourceServiceConnectionTests` 清掉替身与命名客户端匹配；`ResourceBrowserSessionTests` 改由模拟签发方发出宿主与工作区各自声明，验证不同窗口；
   - 前端：错误转换保留 `maxAge`，弹窗与整页回退的登录地址都带上；登录入口字符串接收、TryParse，缺失、非法或超出 1–3600 取 300；
   - OIDC 跨服务 e2e：S2 机器接口目录去掉 `/internal/v1/shared-settings/host`，删 FreshFor 注入；S15 改为正常写入租户策略后，旧令牌仍为 300、新令牌为 120，并把浏览器 403 的实际 `maxAge` 传给登录入口。
4. 本地验证：identity、resource-workspace、identity-all-features 的定向测试与资源全量；推前 `-Tier full -GenerateOnly` 扫交叉形态与 ForbiddenTokens；全量矩阵交 PR CI。
5. 框架只改注释与文档，随 PR 出 beta；回执写 beta 全称，并提示下游按模板同步：删两处回查实现与共享设置客户端，认证中心签三项声明，前端传 `maxAge`。
