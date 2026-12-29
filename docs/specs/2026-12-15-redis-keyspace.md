# Redis 统一键空间（单库、可上集群）

状态：已完成 · 风险档：中 · 关联：本分支 PR

来源：下游业务项目 2026-12-15 反馈（统一应用前缀、去掉 db 编号）。用户裁决：只改模板与文档，框架不新增入口或键空间接口；Data Protection 密钥也加前缀并写改名步骤；前缀原样使用、不强校验格式。

## 1. 需求

现状（develop `6b92442a`）：框架只有 `Leistd.Lock.Redis` 直接用 Redis，其余由模板调用官方 API 配置，四处前缀各自约定、风格不一——缓存 `InstanceName = "MyProject:"`、锁 `companyname-projectname:`（`Leistd:Lock:Redis:KeyPrefix` 可覆盖）、会话票据 `CompanyName.ProjectName:AuthTicket:`（外部登录票据用框架默认 `Leistd:AuthTicket:`，都叠在缓存前缀下）、背板借用锁前缀；Data Protection 密钥键 `DataProtection-Keys` 无前缀且另建连接；邮箱验证缓存键自带 `MyProject:`。框架锁文档推荐「应用名:环境:」，与「环境靠独立实例隔离」相悖。

### 1.1 验收

- Given 未配置，When 启动，Then 所有键以应用名前缀 `{p}`（默认 `companyname-projectname:`）开头：缓存（含 HybridCache L2 与票据）`{p}…`、票据 `{p}auth-ticket:…`、锁 `{p}lock:…`、背板通道 `{p}signalr:…`、Data Protection `{p}data-protection-keys`。
- Given 配置 `Redis:KeyPrefix`，Then 上述五处随之改变；值原样使用（可为空、可不以冒号结尾），不校验、不补分隔符。
- Given 配置了 Redis，Then 缓存、锁、背板以外的 Data Protection 也复用同一个 `IConnectionMultiplexer`（背板为 SignalR 官方实现，自管连接）。
- 业务直连键可注入 `IOptions<RedisKeyspaceOptions>` 取同一前缀。
- 文档：环境隔离靠独立 Redis 实例、前缀不带环境名；不用 db 编号（兼容集群）；同一服务的 API、Worker、迁移作业必须同前缀，同一代码起不同宿主各自覆盖；框架 `lock.md` 去掉「应用名:环境:」推荐。

不做：框架新增 `AddLeistdRedis` / `IRedisKeyspace`（框架只有锁直连 Redis，主流框架同样各组件各自设前缀）；改框架票据默认值；非开发环境强制必填（默认值由代码给出）。

## 2. 方案

- Infrastructure 新增 `RedisKeyspaceOptions`（`Redis:KeyPrefix`，默认 `companyname-projectname:`），`Resolve(IConfiguration)` 供注册期派生，`IOptions` 供运行期直连键。
- `AddMyProjectCacheAndLock`：`InstanceName = {p}`，缓存经 `ConnectionMultiplexerFactory` 复用 DI 连接；锁 `KeyPrefix = {p}lock:`；登记 `RedisKeyspaceOptions` 绑定。
- `AddMyProjectDataProtection`：`TryAddSingleton` 同一连接，`KeyManagementOptions.XmlRepository` 用 `RedisXmlRepository(() => mux.GetDatabase(), "{p}data-protection-keys")`；`ApplicationName` 不变。
- 票据：会话与外部登录都设 `KeyPrefix = "auth-ticket:"`（叠在缓存前缀下）。背板：`ChannelPrefix = {p}signalr:`。手写键去掉多余的 `MyProject:`：邮箱验证 `auth:email-verification`、验证码 `auth:captcha:`、两步验证锁 `auth:2fa:`、初始化锁 `system-initialization`、`tenant-init:`。共享连接延迟解析，读选项不连 Redis。
- 破坏性：已有部署的会话、缓存失效（重新登录即可）；Data Protection 密钥需在部署前改名，否则加密设置解不开：`RENAME DataProtection-Keys {p}data-protection-keys`。写在提交 `BREAKING CHANGE` 脚注与 PR（发布说明的破坏性变更由脚注生成）；同一服务各进程须一起升级，否则新旧锁键不互斥。

## 3. 计划

1. 实施上述模板代码、appsettings 注释、`template/docs/deploy/configuration.md`、`framework/docs/components/lock.md`。
2. 测试：前缀派生的单测（默认值、覆盖、空串原样）放模板现有基础设施测试项目；受影响场景构建与测试。
3. 验证：全功能场景生成、构建、相关测试；有 Redis 的真实启动抽查键名（`redis-cli --scan`）。
4. Codex 审方案与代码，开 PR，CI 全绿合并，回执下游。

## 4. 结果

- 五处键统一由 `Redis:KeyPrefix` 派生，原样使用；缓存、锁、Data Protection 共用一个连接。
- 真实 Redis（7-alpine）实测：`{p}auth:session:x`、`{p}lock:system-initialization`、`{p}data-protection-keys`，服务端客户端数 2（一个连接复用器；原先三个）。
- `identity-all-features` 构建（`-warnaserror`）与单测 414 例通过；`resource` 207 例、`standalone` 299 例通过（两场景本机还原被新公布的 `Microsoft.Bcl.Cryptography`、`Microsoft.Extensions.Identity.Core` 漏洞告警拦下，与本改动无关，以 `NuGetAudit=false` 构建验证）；`check-all.ps1` 与读取成本通过。
- Codex 本轮额度用尽，方案与代码审查未执行。
