---
status: 已完成
---

# 服务连接配置运行期生效

## 1. 需求

来源：下游基础架构线代「服务客户端界面管理」线提出（v2.0.1 源码核对的 6 个缺口）。业务方把 `Leistd:ServiceAuth` 的 ClientId/ClientSecret 与服务客户端的 BaseAddress 放进宿主级设置（`Settings.Hosting`），Authority 仍是部署键。

原则：组件只按 `IOptionsMonitor` 读取、随配置变化生效，值放在哪个配置源（部署文件、密钥文件、宿主级设置）由宿主决定。部署期必有的值在启动时校验；可能由运行期配置源补上的值在使用时校验。

| 缺口 | 处理 |
| --- | --- |
| 1 ServiceAuth 运行期不能改 | 采纳：注册与处理器改读 `IOptionsMonitor`，ServiceAuth 变化时重算 OpenIddict 客户端选项 |
| 2 启动校验先于宿主级设置推进 | 采纳：Authority 启动校验；ClientId/ClientSecret 取令牌时校验；远端租户存储的 BaseAddress 回源时校验 |
| 3 BaseAddress 首次读取后固定 | 采纳并修复（不只写文档）：每次创建 HttpClient 读当前值 |
| 4 一次性宿主没有「立即应用」入口 | 采纳：`IHost.ApplyHostSettingsAsync()` |
| 5 不同设置名绑定同一配置键不报错 | 采纳：绑定时抛出 |
| 6 多宿主共库按设置名区分的指引 | 采纳：写进 settings.md |

### 验收（Given/When/Then）

1. Given `Leistd:ServiceAuth` 只有 Authority，When 宿主启动，Then 启动成功；When 发起机器调用，Then 抛出 `OptionsValidationException`，消息按实际路径报 ClientId、ClientSecret 键名。Given Authority 缺失或非法，Then 启动即失败（同现状）。
2. Given 已用旧 ClientId 取过令牌，When 配置源把 ClientId/ClientSecret 改成新值并触发重载，Then 下一次机器调用以新凭据向令牌端点认证（不重启）。
3. Given 远端租户存储的 BaseAddress 只在运行期配置源，When 宿主启动，Then 启动成功；BaseAddress 缺失时回源调用抛出含键名的异常；填写非绝对地址照旧启动即失败。
4. Given 服务客户端 BaseAddress 改变并重载，When 之后新建的 HttpClient 发请求，Then 用新地址。
5. Given 一次性宿主（迁移程序）`AddHostSettings` + `UseHostSettings`、不调用 `StartAsync`，When 调用 `host.ApplyHostSettingsAsync()`，Then 库里的宿主级设置推进到配置，之后首次读取的选项用设置值。
6. Given 同一宿主内两个不同设置名绑定到同一配置键（大小写不敏感），When `AddHostSettings`，Then 抛出 `InvalidOperationException` 并列出两处登记。

## 2. 方案

- **ServiceAuth**（`Leistd.ServiceClient.OAuth`）
  - `ServiceAuthenticationOptionsValidator.Validate` 只校验 Authority（启动与每次重算）；新增 `ValidateCredentials` 供处理器取令牌前调用，失败抛 `OptionsValidationException`，消息格式与原来相同。宿主级设置整组校验因此不会因凭据暂缺而拒绝 Authority 以外的更新。
  - OpenIddict 注册的 `Configure` 改依赖 `IOptionsMonitor<ServiceAuthenticationOptions>.CurrentValue`；凭据为空时不添加注册（取令牌处已先报错）。
  - 新增 `IOptionsChangeTokenSource<OpenIddictClientOptions>`：订阅 ServiceAuth monitor 的 `OnChange`（在 ServiceAuth 重算完成后才发出），据此让 OpenIddict 客户端选项失效并在收到通知后重算（官方服务都经 `IOptionsMonitor<OpenIddictClientOptions>.CurrentValue` 读取）。不直接转发底层配置的重载令牌：同一令牌上的回调按逆注册顺序执行，OpenIddict 选项可能先于 ServiceAuth 重算而取到旧凭据（方案审查阻塞项 1）。与配置源无关。
  - 两个处理器改读 `IOptionsMonitor`；缓存键已含 Authority 与 ClientId，换凭据后自然取新令牌。只换密钥、ClientId 不变时，已缓存令牌用到过期为止。
- **BaseAddress**（`Leistd.ServiceClient.Core`）：`ConfigureHttpClient` 改读 `IOptionsMonitor<TOptions>.CurrentValue`。`ForwardCorrelationId` 仍读 `IOptions`（处理器随管道缓存，进程内一致）。
- **远端租户存储**（`Leistd.MultiTenancy.ServiceClient`）：验证器对 BaseAddress 只在有值时要求绝对 URI，缓存时长仍启动校验；存储回源前 BaseAddress 为空时抛 `InvalidOperationException`，消息报实际键名。存储是类型化客户端、构造时取得 `HttpClient`：连接解析器与缓存库目录已按次新建作用域解析存储；迁移目标提供器原先在构造时持有存储，改为枚举时才解析，迁移程序迁完宿主库、推进设置后再枚举也能用上新地址（方案审查阻塞项 2）。
- **Settings.Hosting**
  - `ApplyHostSettingsAsync(this IHost, CancellationToken)`：要求已 `UseHostSettings`，在新作用域里执行一次应用；异常照常抛给调用方（一次性宿主自行决定是否继续）。
  - 绑定器在 `Add` 时检查其他设置名的配置键（`OrdinalIgnoreCase`）冲突。
- **文档**：service-client.md（校验时机、运行期变更语义、缓存令牌）、settings.md（宿主选择配置源的说法；一次性宿主入口；多宿主共库按设置名区分；同键冲突）、multi-tenancy 远端存储的 BaseAddress 说明。

### 不做

- 不为 Authority 的运行期变化做额外处理以外的事：它同样随重算生效，但仍是启动必填。
- 不按「只换密钥」主动作废已缓存令牌：令牌本身仍有效，过期后自然换新。

## 3. 计划

1. 框架改动与单元/集成测试：先写修复前失败的用例（验收 1–6），再实施。
2. 受影响测试：`AuthenticationRegistrationTests`、`OfficialClientTests` 里按三项失败断言的用例改为只报 Authority。
3. 文档同步；打包检查 XML 与随包文档。
4. 模板不需要改代码；PR CI 跑受影响场景。
5. 合并后按实际 Release 的 beta 版本写回执，发 `term_e346f1cd`，抄送 `term_3fd08390`。

## 4. 验证

- 组件测试（本机 runner，`-warnaserror`）：service-client 228/228、multi-tenancy 458/458、settings 218/218。
- 验收 1–6 对应用例：`Custom_validation_reports_actual_configuration_path`、`Credentials_changed_at_runtime_take_effect_on_the_next_machine_call`（错误密钥使旧注册入缓存后重载为正确密钥，令牌端点接受）、`Missing_base_address_fails_on_lookup_with_the_actual_configuration_key`、`A_resolved_migration_target_provider_uses_the_address_configured_afterwards`、`A_base_address_changed_at_runtime_applies_to_clients_created_afterwards`、`A_one_shot_host_applies_stored_values_without_starting`、`Different_settings_bound_to_the_same_configuration_key_are_rejected_at_registration`。
- 文档闸门：锚点、源码引用、废弃词与公开内容扫描通过。
- Codex：方案审查两条阻塞（OpenIddict 重算顺序、迁移目标提供器持有存储）已落实；代码复审一条阻塞（远端存储注册入口 XML）已修正，结论通过。
- 模板不需要改动；跨场景由 PR CI 覆盖。
