# 敏感操作近期验证：可配置、只认多因素

状态：已实施，待代码审查

来源：用户 2026-12-05 决定，参考下游 Identity 的「敏感操作近期验证」。
- 模板在系统设置里提供开关和有效时长（默认 5 分钟）。
- 近期验证只认多因素。

## 1. 需求与验收

### 1.1 现状

- **本地身份形态（Identity、Standalone）**：`ReauthenticationGuard` 的窗口是写死的常量 15 分钟，看会话的 `auth_time`。窗口外由请求自带口令、验证码或通行密钥任意一种证明。
  - 覆盖范围：本人账户安全（改口令、两步验证、通行密钥、外部账号）、管理员改他人敏感信息（改邮箱、重置口令、重置两步验证），以及机器客户端和服务 API 的写操作。
  - 角色、权限、启停用户都不覆盖。
- **资源服务形态**：框架 `[RequireStepUp]` 按配置 `Leistd:Security:StepUp`（`Enabled`、`MaxAge` 默认 15 分钟）判定会话的 `acr=mfa` 与 `auth_time`，不能在系统设置里改。

### 1.2 需求

1. **新增设置组「近期验证」**，租户级，属于安全设置。
   - `Security.RecentVerification.Enabled`：管理他人的敏感操作是否要求近期验证，默认开启。
   - `Security.RecentVerification.WindowMinutes`：有效时长，默认 5，范围 1–60。
2. **近期验证只认多因素**：本地会话 Cookie 带多因素标记（`amr=mfa`，`MultiFactorClaims`），且认证时刻（`auth_time`）在时长内。资源服务沿用令牌里由 Identity 映射出的 `acr`。
   - 本人没有可用的第二因子、且组织也没有强制两步验证时，改为要求时长内重新登录过（用口令也算），不强迫登记因子。
   - 组织强制两步验证但本人还没有第二因子时，提示先去设置。
3. **窗口外的验证在页面内完成**：弹出「确认是你本人」，选身份验证器、通行密钥或邮箱验证码（视本人已有的因子）。
   - 通过后当前会话就地升级为多因素，认证时刻改为此刻，原请求自动重发。
   - 时长内的后续敏感操作不再询问。
4. **开关只控制「管理他人」的敏感操作**：
   - 角色的新建、修改、删除；角色权限的配置；
   - 用户的新建（带角色时）、启用、停用、换角色、批量启停与批量分配角色；
   - 管理员改他人邮箱、重置他人口令、重置他人两步验证；
   - 租户人员访问的修改（有该形态时）。
5. **始终要求、不受开关影响**：
   - 本人账户安全：改口令、两步验证、通行密钥、外部账号、改邮箱；
   - 机器客户端与服务 API 的写操作；
   - **修改这组设置本身**（两项设置的写入与清除）。
6. **资源服务形态**：
   - 资源服务的系统设置里同样提供这两项（本服务自己的租户设置）；
   - 框架的 `IStepUpPolicyProvider` 改为从设置读取，`max_age` 随之变化；
   - 修改这两项本身要求近期验证（`RequireFactor = true`）。
7. **策略被修改后**，向其他管理员发送安全提醒（有通知功能的形态）。

### 1.3 验收（Given / When / Then）

1. **默认值与范围**
   - Given 新生成的项目，When 打开系统设置的安全分组，Then 看到「近期验证」，开关为开、时长为 5 分钟。
   - When 填 0 或 61，Then 被拒绝。
2. **只认多因素**
   - Given 管理员已启用身份验证器，口令登录后（会话不是多因素），When 删除一个角色，Then 弹出「确认是你本人」，只提供身份验证器、通行密钥、邮箱验证码，不提供口令。
   - When 验证通过，Then 删除自动重发成功。
3. **时长内不再询问**
   - Given 刚完成验证，When 时长内再修改角色权限，Then 不再询问。
   - Given 超过设置的时长，When 再次修改，Then 再次询问。
   - When 把时长改为 1 分钟，Then 下一次判定按 1 分钟，不用重启。
4. **没有第二因子的账号**
   - Given 管理员没有第二因子、组织未强制两步验证，When 登录后时长内操作，Then 放行。
   - When 超过时长，Then 要求重新登录（或在对话框里输口令）。
   - Given 组织强制两步验证而本人还没有因子，Then 提示先去设置两步验证。
5. **开关**
   - Given 关闭开关，When 删除角色、重置他人口令，Then 不再询问。
   - When 修改本人口令、新建机器客户端，Then 仍然询问。
   - When 修改这两项设置本身（含清除），Then 始终询问。
6. **取消**
   - When 在「确认是你本人」里取消，Then 原操作不提交。
   - 设置页的开关回到原值（用 `aria-checked` 断言实际显示，且取消后没有提交或重发）；「验证有效期」是数字输入框，按通用规则取消后保留输入的草稿。
7. **资源服务**
   - Given 资源服务把时长设为 2 分钟，When 超过 2 分钟后改用户角色，Then 新标签页跳认证中心验证，挑战带 `max_age=120`，完成后重发成功。
8. **安全提醒**：Given 有通知功能，When 修改策略，Then 其他管理员收到安全提醒。
9. **端到端**：在本机有头浏览器里走通验收 2、3、5、6、7。

## 2. 设计

### 2.1 设置

- **定义**：`SettingDefinitionProvider` 的安全分组（本地身份）、资源服务的设置分组各加两项。
  - 开关：`AsBoolean`，默认 `true`。
  - 时长：`AsInteger(1, 60)`，默认 5。
  - 时长的默认值、最小值、最大值在一处常量里维护。
- **读取**：新增策略读取 `RecentVerificationPolicy`，返回 `(Enabled, Window)`，经现有设置读取（`ISettingProvider`）按当前租户取值。
  - 值缺失或越界时回到默认值，结果只可能更严，不会更松。
- **写入保护**：新增 `RecentVerificationSettingChangeValidator`（`ISettingValueValidator`），对两项的写入和清除都调用「始终要求」的判定。
- **前端**：
  - `SETTING_SECTIONS` 增加「近期验证」小节，开关作为首项，时长单位为分钟。
  - 关闭开关时二次确认（`SETTING_CONFIRMATIONS`）。
  - 设置页提供 `SETTING_WRITE_GUARD`，在写入被要求近期验证时弹出确认身份对话框并重发。

### 2.2 本地身份形态的判定

`ReauthenticationGuard` 改为按策略判定，删除写死的常量。提供两个入口，签名在实施时沿用现有命名：
- **管理他人用**：开关关闭时放行，否则同下。
- **始终要求**：
  - 会话 `acr=mfa`，且认证时刻在时长内：放行。
  - 本人没有第二因子、组织未强制两步验证：认证时刻在时长内即放行。
  - 其余情况拒绝：
    - 有第二因子时返回 `Auth:RecentVerificationRequired`，前端弹出多因素验证；
    - 强制两步验证而本人没有因子时，返回现有的设置引导码；
    - 没有任何凭证时沿用 `Auth:SignInAgainRequired`。

**取代逐请求证明**：现在写请求体里的口令、验证码、通行密钥证明全部去掉。
- 验证统一走 `POST /api/v1/auth/step-up`：会话就地升级为多因素，认证时刻改为此刻。
- 之后重发原请求即可通过。
- 这组 step-up 端点从只在 Identity 形态放宽到所有本地身份形态（Standalone 也用）。
- **影响的请求体**：用户管理、本人账户安全、机器客户端、服务 API 的 DTO 去掉证明字段，前端 `injectReauthentication` 改为先验证再重发。
- 没有第二因子的账号，由对话框里的口令重新验证本人：新增端点，通过后刷新认证时刻、不加 `mfa`。

**失败计数与锁定**沿用 step-up 端点现有的处理（验证码错误计入登录锁定）。

**覆盖点**：在需求 4、5 列出的应用服务入口各调用一次；角色权限的组件端点用端点过滤器（端点元数据）调用同一判定。

### 2.3 资源服务形态

- 替换框架的 `IStepUpPolicyProvider`：从本服务的设置读取 `Enabled` 和 `MaxAge = Window`，配置 `Leistd:Security:StepUp` 只作为部署时的兜底默认值。
- 设置写入端点现有的 `[RequireStepUp]` 保留。修改这两项设置本身用 `RequireFactor = true`，不受开关影响。

### 2.4 前端

- `injectReauthentication` 收到 `Auth:RecentVerificationRequired` 时，弹出「确认是你本人」，先取本人可用的方式（复用 `GET /api/v1/auth/step-up`）：
  - 身份验证器：填验证码；
  - 通行密钥：浏览器认证；
  - 邮箱验证码：先发送再填写（有邮件功能时）。
- 通过后重发原请求；取消时不提交。
- 没有第二因子的账号收到 `Auth:ReauthenticationRequired` 时，对话框只提供口令。
- 角色、权限、用户启停等页面接入同一个 `injectReauthentication`（这些页面目前没有接入）。

### 2.5 不做

- 跨服务共享这组设置：Identity 与资源服务各管各的，因为验证都发生在认证中心，`max_age` 由资源服务按自己的设置传入。
- 「上次验证时刻」单独存储：用会话的认证时刻即可。


## 2.6 审查后的补充（第 1 轮，覆盖前文冲突处）

**本地判定的声明**
- 本地判定读会话 Cookie 的 `amr=mfa`（`MultiFactorClaims`）与 `auth_time`，不读 `acr`。
- `POST /api/v1/auth/step-up` 已经调用 `UpgradeToMultiFactorAsync(authenticatedNow: true)` 更新同一服务端票据，验证后重发即可通过。
- 验收用真实 Cookie 走「验证 → 重发成功 → 窗口内第二个动作直接成功」，Identity 与 Standalone 各覆盖一次。

**因子登记与账户安全入口**（每个入口只做一次近期验证判定）

| 入口 | 判定 |
| --- | --- |
| 登记**第一个**因子（启用身份验证器的开始与确认、取通行密钥注册选项与完成、启用邮箱验证码） | 认证时刻在时长内即可，不要求 `mfa`（此时还没有因子）。强制两步验证的受限会话照常可以完成登记 |
| 已有因子后的变更：换绑验证器、添加第二个因子、停用验证器或邮箱验证码、删除通行密钥、重发恢复码 | 要求近期多因素（会话） |

- 动作专用输入保留：确认新验证器的验证码、通行密钥注册的断言，属于登记本身的证明，不是再认证。
- 依赖「守卫返回的凭证类型」的旧逻辑（换绑、恢复码重发）改为依赖会话判定，不要求同一 TOTP 再输一次。

**无因子与外部登录账号**
- 有本地口令、无第二因子、组织未强制两步验证：超出时长返回 `Auth:ReauthenticationRequired`，对话框只给口令。
- 只有外部登录、没有任何本地凭证：返回 `Auth:SignInAgainRequired`。
- 新增口令验证端点：
  - 只供当前 Cookie 本人使用，复用登录失败计数与锁定；
  - 成功后刷新 `auth_time`，并移除票据上可能残留的 `amr=mfa`（例如删掉最后一个通行密钥后），保持单因素语义。
- 可用方式沿用 `TwoFactorMethodResolver`，区分「确实没有因子」与「已启用但暂不可用」。本地对话框与 OIDC step-up 页用同一组方式（含恢复码），提交端不变。

**资源服务**
- `IStepUpPolicyProvider` 以 Scoped 替换框架的 Singleton，因为 `ISettingProvider` 是 Scoped。
- 资源服务的这两项设为**宿主级**（全局一份），避开工作区租户与新标签页登录入口的租户解析问题。
- 默认值：显式的部署配置 `Leistd:Security:StepUp` 作为定义默认值，未配置时为 5 分钟；界面显示、运行时读取、清除后的基线用同一来源。
- 资源服务普通操作保留框架现有的「无因子豁免」（直接放行）。本地形态对无因子账号要求时长内登录过，两边差异写进文档。
- 设置写入端点改用端点过滤器（参数绑定之后运行）：
  - 写入或清除这两项时，以 `RequireFactor = true` 判定 step-up；
  - 其余设置保留现有 `[RequireStepUp]`；
  - 失败时复用框架的挑战响应（浏览器 403 `Security:StepUpRequired`，Bearer 401 RFC 9470）。
- 验收：
  - 开关关闭且会话不满足时，写这两项仍然挑战，会话已满足时直接保存；
  - 普通设置与这两项分别验证；
  - 宿主设置不同时长时，断言实际 OIDC 请求的 `max_age`；
  - 保留纯 Bearer 挑战的断言。

**覆盖入口（按形态）**

| 形态 | 开关控制（管理他人） | 始终要求 |
| --- | --- | --- |
| 本地身份 | 角色的新建、修改、删除；角色授权替换（沿用具名端点 `ReplaceGrantsName(Role)` 挂接）；用户新建（仅显式 `RoleIds`，默认角色照常分配）、启用、停用、换角色；批量启停与批量分配角色（在 `ExecuteBatchAsync` 前判定一次）；改他人邮箱、重置他人口令与两步验证；租户人员访问的授予、修改与移除 | 本人账户安全；管理员入口编辑自己的邮箱或把自己标为已验证；机器客户端与服务 API；这两项设置 |
| 资源服务 | 角色的新建、修改、删除与授权替换、用户启停、换角色与批量分配（`[RequireStepUp]`，受 `Enabled` 控制） | 这两项设置（过滤器、`RequireFactor = true`）。既有的设置写入保护保留 |

**实施清单补充**
- 后端放开 `AuthController`、`IAuthAppService`、`AuthAppService` 中 step-up 的形态条件（改为本地身份）；Identity 专有的 OIDC 回跳页保持原条件。
- 前端放开 `account-service.ts` 的本地验证 API；盘点所有 `injectReauthentication.execute` 调用方。外部账号回调的 `handleError` 改为先验证、再重发，确认身份仍在消费外部票据之前完成。
- 旧的通行密钥确认端点与带证明字段的 DTO 随调用方一并删除。
- 新错误码同步 HTTP 映射与前端 `api-error-codes.ts`。
- 测试补充：
  - 改写 `TwoFactorReauthenticationTests`、`PasskeyReauthenticationTests`、`ReauthenticationLockoutTests`、`ExternalLoginLinkTests`、`ServiceAccessTests`、`ResourceStepUpTests` 与 Mock。
  - 设置回退用实际保存与清除验证；资源服务的取消经全局拦截器，同样验证表单恢复。
  - 批量操作在挑战之前零写入。
  - 关闭开关后，本人邮箱与机器写入口仍受保护。
- 安全提醒复用提交后的 `SettingChangedEvent`：收件人为该策略所属范围内除操作者以外的管理员，仅在 `IncludeNotifications` 时生成。

**设置回退规则**：值缺失或越界时取默认值（本地 5 分钟；资源服务按上文）。删掉「只会更严」的说法。

**§1.3.2 的构造**：用「记住设备」免第二步登录，得到已启用身份验证器的单因素会话。普通口令登录会直接进入登录第二步，构造不出这种会话。

## 2.7 下游补充（采纳）

- **面向用户的用词**（下游已与用户确认）：
  - 设置组：「敏感操作二次验证」，英文 Step-up verification for sensitive actions；
  - 时长：「验证有效期」，英文 Verification valid for (minutes)；
  - 对话框和提示里不再出现「近期两步验证」，`template/docs/standards/frontend-ui.md` 一并改；
  - 代码与设置键沿用 `RecentVerification` 命名。
- **设置写入取消的时序**：写入守卫同步完成时（例如直接返回 `EMPTY`），开关来不及重绘，会停在新值上。回退改为不依赖守卫完成的时机：沿用现有确认取消的「回拨控件值」做法，不依赖守卫完成的时机。补一条「取消」的 spec（断言开关的 `aria-checked`，且没有提交或重发），同时覆盖同步完成和异步完成两种情况。
- **默认有效期**：5 分钟，与下游一致。

## 2.8 审查后的补充（第 2 轮）

**资源服务读宿主级设置**
- 策略提供器显式按宿主上下文读取这两项（宿主读取路径，例如切换到宿主作用域后再读），租户请求的判定和 OIDC 登录入口读到的是同一份值，不会抛 `HostScopeUnavailableException`。
- 验收：宿主把有效期设为 2 分钟后，租户的实际写请求按 2 分钟挑战，OIDC 请求的 `max_age` 为 120。

**本地工作区的本人凭证**
- 判定「是否有第二因子」和「有没有本地口令」时，按 `home_sub` 查宿主账号本人，不按工作区的成员投影 `currentUser.Id` 查。
- 开关取哪个租户的策略、业务授权，仍按当前工作区。
- 补一个用例：记住设备后进入 Identity 工作区，写入时被挑战，验证后重发成功。

**受限会话超过有效期后的首个因子登记**
- 「受限」按是否有独立因子（身份验证器或通行密钥）判定。只有邮箱验证码的账号，也可以登记第一个身份验证器或通行密钥。
- 登记入口在会话超过有效期时返回 `Auth:SignInAgainRequired`，复用现有「重新登录后回到设置页」的流程。
- 补一个用例：会话过期后重新登录，完成登记。

**资源服务的设置写入只判一次 step-up**
- 移除共用 `current-tenant` 路由上的 `[RequireStepUp]`。
- 由同一个绑定后过滤器判定：普通设置用 `RequireFactor = false`，这两项用 `true`，沿用框架的挑战响应。

## 2.9 代码审查后的修正（PR #361 第 1 轮）

- **重发成功后对话框收起**：`injectReauthentication().execute` 在把成功值交给订阅方**之前**收起对话框。设置页等用 `firstValueFrom` 的调用方收到第一个值即同步退订，等不到 `complete`。
- **登记的完成步骤同样接入确认身份**：确认身份验证器、完成通行密钥注册、确认邮箱验证码都经 `reauth.execute` 提交。
  - 首个因子超出有效期时给「重新登录」，登录回来重新开始登记；已有因子时弹出多因素验证，验证后重发同一份确认（验证码、注册凭据）。
  - 后端各完成入口先判定、后消费挑战，重发可以通过。
- **资源服务的默认有效期断言改为 5 分钟**（`max_age=300`）；宿主把有效期设为 2 分钟后，实际 OIDC 登录重定向的 `max_age` 为 120（集成测试与跨服务验收 S15 各一处）。
- **资源服务启用通知时的策略变更提醒**：处理器在资源服务形态接受宿主级的 `SettingChangedEvent`，按宿主上下文查收件人（经角色持有安全设置权限的启用用户与超级管理员，排除操作者）。
  - 安全提醒的类型、发布接口与经通知组件的实现在该形态一并生成，只含这一种提醒；通知类型 `Security` 与前端图标随之放开。
  - 提醒链接指向系统设置的安全分组（`/platform/settings/security`），其余提醒仍指向本人账户安全。

## 2.10 第二轮代码审查后的补充

- **首个因子登记时的重新登录**：从资源服务的 OIDC 流程进入首个因子登记、中途超过有效期需要重新登录时，把原始的内层回跳地址（`/connect/authorize?...`）传给两个登记对话框。重新登录后继续同一个授权请求。
- **模拟登录会话**：模拟会话的二次验证永远不算数。需要二次验证的操作直接返回 `Auth:ImpersonationRequiresOwnSession`（结束模拟、用本人会话操作），不再弹出一个过不去的确认身份框。开关关闭时，「管理他人」的操作照常放行。这与旧守卫及下游「模拟会话一律拒绝」一致。
- **e2e**：「确认身份」用例改为「记住设备」构造的单因素会话：改邮箱时弹出身份验证器验证，重发成功后，有效期内第二次修改不再询问。

## 2.11 用户决定：资源服务复用 Identity 的策略（覆盖 §1.2.6、§2.3、§2.6 资源服务部分、§2.8 资源服务部分）

用户 2026-12-05：资源服务不应有自己的这组设置，应复用 Identity 的设置，与下游一致（下游各业务服务经 Identity 读取）。

- **Identity**：
  - 两项设置定义标为 `IsShared`。
  - 用框架的 `MapSharedSettings` 挂出通用共享设置端点 `/api/v1/internal/shared-settings`，策略为 `ApiPolicies.IdentityMachine`，与其他 internal 机器端点相同。
  - 不新增专用接口，与下游一致。
- **资源服务**：
  - 删除 §2.6/§2.8 加入的 `Security` 设置组、`App.Settings.Security` 权限、两项设置定义、`SettingWriteStepUpFilter`、`RecentVerificationDefaultsOptions`，以及资源服务形态的策略变更提醒（提醒只在 Identity 发）。
  - 设置写入端点恢复原有的 `[RequireStepUp]`。
  - 端点继续用框架的 `[RequireStepUp]`，判定与挑战沿用 `StepUpAuthorizationHandler`。
  - 只替换策略来源：`SharedStepUpPolicyProvider` 实现框架的 `IStepUpPolicyProvider`，经框架的 `ISharedSettingReader`（`AddSharedSettingsClient`，`Leistd.Settings.ServiceClient` 自带缓存）按当前租户读取 Identity 的这两项。机器身份和地址沿用现有的 Identity 服务客户端配置。
  - 读取失败时沿用共享组件的约定，与下游一致：
    - Identity 暂时不可达时，继续使用缓存的旧值（最长 `MaxStaleness`，默认 1 小时）；
    - 完全没有缓存时，用默认值（开启、5 分钟）。
    - Identity 不可达且没有缓存属于低概率情形，此时可能比租户配置略松，接受。
  - 资源服务补充 `Leistd.Settings.ServiceClient` 的集中包版本与项目引用（按形态条件）。
  - 配置 `Leistd:Security:StepUp` 只保留 `Acr` 的口径。
- **租户**：
  - 判定按操作所在的租户读取：工作区操作取工作区租户，宿主操作取 `host`。
  - 资源服务的验证登录入口（`ResourceAuthController.LoginAsync` 的 `stepUp`）新增可选参数 `workspace`，前端在工作区页面发起验证时带上；入口解析出租户后读同一份策略，写入 `max_age`。
- **浏览器验证沿用被拒请求的租户**：
  - HTTP 拦截器把被拒请求最终使用的 `X-Workspace` 交给 `StepUpService`，新标签页与整页回退都带上 `workspace` 参数。
  - 登录入口有 `workspace` 时，先解析并进入该租户作用域，再经 `ISharedSettingReader` 读策略、写 `max_age`，并保留回调对原本人会话的绑定。
  - 没有该参数时，沿用已验证 Cookie 的租户声明。
- **验收（替换 §1.3.7）**：
  - Given Identity 把宿主的有效期设为 2 分钟，When 资源服务的宿主操作超过 2 分钟，Then 挑战，OIDC 请求带 `max_age=120`。
  - Given Identity 把某租户的有效期设为 3 分钟，When 该租户工作区里的操作，Then 按 3 分钟判定，`max_age=180`。
  - When Identity 关闭开关，Then 资源服务里「管理他人」的操作不再挑战。
  - Identity 刷新时不可达、但缓存里开关为关闭：仍沿用旧值（放行），直到 `MaxStaleness` 过期。
  - 没有可用缓存且 Identity 不可达：按默认值（开启、5 分钟）挑战（用例用未完成多因素或已超过 5 分钟的会话）。
  - 工作区里被拒的请求经验证后重发成功，OIDC 请求的 `max_age` 等于该工作区租户的有效期。
  - Identity 关闭开关时，资源服务的普通系统设置写入（`[RequireStepUp]`，`RequireFactor=false`）同样不再要求二次验证。
  - 跨服务 e2e S15：先在 Identity 设好策略，再让资源服务首次读取（或用可控时钟跨过 `FreshFor`）；同步删除资源服务本地设置的夹具、Mock 和旧配置说明。
  - 资源服务的系统设置里没有「敏感操作二次验证」，也没有安全分组。

## 3. 实施计划

1. **后端设置与策略**：两项设置及其常量、`RecentVerificationPolicy`、写入保护校验器、错误码与中英文词条。
2. **判定**：重写 `ReauthenticationGuard`（两个入口），去掉各 DTO 的证明字段；放宽 step-up 端点的形态条件；新增无因子账号的口令验证端点。
3. **覆盖点**：角色、权限（端点过滤器）、用户管理、租户人员访问接入「管理他人」入口；本人账户安全、机器客户端、服务 API、设置本身接入「始终要求」入口。
4. **资源服务**：设置定义与读取设置的 `IStepUpPolicyProvider`。
5. **安全提醒**：策略修改事件的处理器（`IncludeNotifications`）。
6. **前端**：设置小节、确认身份对话框改为多因素方式、`SETTING_WRITE_GUARD`、各页面接入；Mock 与中英文案。
7. **测试**：
   - 单测：策略的回退、时长判定、各分支的错误码。
   - 集成测试：验收 1–8，用测试时钟推进时间；沿用 `SensitiveChangeReauthenticationTests` 并改写为多因素语义；step-up 端点在 Standalone 下可用。
   - 前端 spec：确认身份对话框的多因素方式、取消、重发；设置小节；开关取消后回到原值。
8. **文档**：`template/docs/standards/auth.md` 的确认身份与 step-up 章节；部署配置中关于 `Leistd:Security:StepUp` 兜底的说明。
9. **生成与验证**：`identity`、`identity-workspace`、`identity-all-features`、`standalone`、`resource` 生成、构建、测试；`-Tier full -GenerateOnly`；本机有头闭环覆盖验收 9。

## 4. 验证

- **后端**：
  - identity-all-features：单测 396/396；集成测试全量 871/872，失败的 `RealTimeSubscriptionTests` 修复后，与 `RecentVerificationTests` 等相关类重跑 19/19。
  - standalone：单测 296/296；定向集成测试 50/50（step-up 端点在 Standalone 可用）。
  - resource-workspace：单测 209/209；定向集成测试 56/56（含宿主有效期 2 分钟 → `max_age=120`、两项设置写入始终要求多因素）。
  - 以上 Release 构建开启警告即错误，均 0 错误。
- **前端**：
  - identity-all-features 全量 182 个文件、2098 条通过。
  - standalone、identity、resource-workspace 受影响的 spec 分别 1022、1145、707 条通过。
  - lint 与 tsc（app 和 spec）均通过。
  - 设置取消的用例覆盖守卫当场完成（`EMPTY`）与稍后完成两种情况；去掉修复后，当场完成的用例失败。
- **静态闸门**：using 守卫检查通过（675 个文件）；读取成本、i18n、错误码、Mock 覆盖等检查通过。
- **与规格的偏离**（送审时点名）：
  - 口令重新验证端点在 `me/` 下：`/api/v1/auth/me/reauthentication/password`。
  - 资源服务新增 `Security` 设置组与 `App.Settings.Security` 权限。
  - 守卫对没有登录主体的进程内调用放行。
  - 停用两步验证改为要求近期多因素；用恢复码登录的会话算多因素；已启用时再开始设置即走换绑。
  - 管理员对自己的敏感操作始终要求验证。
- **未验证**：
  - 工作区里记住设备后按 `home_sub` 的用例；
  - 租户人员访问的测试；
  - 带邮件功能的形态与 `-Tier full -GenerateOnly`（交 CI）；
  - 本机有头闭环（待做）。

### 4.1 §2.11 与模拟会话登记首个因子（PR #361 第 3 轮）

- **实施**：Identity 两项标 `IsShared`，`MapSharedSettings` 挂在 `/api/v1/internal/shared-settings`（`ApiPolicies.IdentityMachine`，仅签发形态）。资源服务删去本地设置组、权限、两项定义、写入过滤器、默认值选项与策略变更提醒；设置写入恢复 `[RequireStepUp]`；`SharedStepUpPolicyProvider` 经 `ISharedSettingReader` 读取，客户端在 Infrastructure 的 Identity 客户端组里注册（设置名放 `IdentitySharedSettings`，与 Identity 定义同名）。登录入口按 `workspace` 参数解析租户后读策略；拦截器把被拒请求的 `X-Workspace` 交给 `StepUpService`。模拟会话登记首个因子返回 `Auth:ImpersonationRequiresOwnSession`。
- **测试替身**：资源服务集成测试默认把共享设置客户端的传输换成 `IdentitySharedSettingsStub`，并摘掉取机器令牌与弹性重试；读取器、缓存、旧值与兜底照常走组件。
- **验证**（Release、警告即错误，0 警告 0 错误）：
  - identity-all-features：定向单测 28/28（含模拟会话首个因子用例）；定向集成测试 105/105（含机器读共享设置端点）。前端受影响 spec 55 个文件 924 条通过，lint 通过。
  - resource-workspace：定向单测 42/42；定向集成测试 98/98（宿主 2 分钟 → `max_age=120`；工作区租户 3 分钟 → `max_age=180`、回调签入原会话后带工作区重发成功；Identity 关开关后换角色与普通设置写入不挑战；不可达时缓存的「关闭」照常放行；无缓存且不可达按开启、5 分钟挑战，多因素但超 5 分钟的会话同样挑战）。前端受影响 spec 两轮（设置、拦截器、step-up、通知 14 个文件 247 条；Mock 与 step-up、拦截器 19 个文件 216 条）通过，lint 通过。
  - resource-notifications：构建通过；单测 207/207，定向集成测试 77/77。
  - OIDC 跨服务 e2e（`-SkipPack`）全部场景通过，S2 含机器读 `shared-settings/host`，S15 断言 Identity 宿主 2 分钟后宿主挑战 `max_age=120`、租户会话仍为 300。
  - `scripts/check-all.ps1` 通过。
- **未验证**：standalone、identity 等其他形态未在本轮生成（交 CI）；资源服务全量集成测试未跑；本机有头闭环未做。
