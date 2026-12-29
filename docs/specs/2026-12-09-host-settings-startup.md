# 宿主设置启动时序与就绪

- 状态：已完成
- 风险档：中（设置组件启动顺序、新增健康检查，模板登记一处）
- 来源：下游业务线 2026-12-09 反馈：服务凭据改由宿主设置提供后，Worker 启动 9 秒时取机器令牌报 `ClientSecret is required`，下一轮自愈。登记在 `AddHostSettings` 之前的托管服务会在设置未加载时运行；启动期应用失败只记告警，回落值删除后带空值运行且无探针发现。

## 1. 需求

现状：`HostSettingStartupService` 是普通 `IHostedService`，在 `StartAsync` 推入设置。托管服务按登记顺序执行 `StartAsync`，先登记的托管服务（含 `BackgroundService`，其 `ExecuteAsync` 在 `StartAsync` 里启动）会在设置推进前读到部署配置。正确性只靠登记顺序。

### 1.1 验收

- Given 某托管服务登记在 `AddHostSettings` 之前，When 宿主启动且库里有该设置，Then 它在 `StartAsync` 里读到的已是设置值（应用在所有托管服务的 `StartAsync` 之前完成）。
- Given 启动时应用失败（读取异常），When 宿主启动，Then 不阻断启动（照旧记 4203），但就绪检查 `host-settings` 为 Unhealthy；之后任一次应用成功（周期刷新默认 30 秒、写入后即时应用、`ApplyHostSettingsAsync`），转为 Healthy。在框架层用可控存储验证；模板在 `app.Run()` 前有迁移门槛，库未迁移时本就不启动，模板只验探针接线。
- Given 库里没有宿主设置，When 启动，Then Healthy（部署配置即预期值）。
- Given 首次一组被整组校验拒绝，Then 仍为 Unhealthy（实际仍在用部署配置）；同组重试仍 Unhealthy；修正后 Healthy；已 Healthy 后新组被拒仍 Healthy（沿用已接受的一组）。
- 文档写明：托管服务的 `StartAsync` 起可依赖已推进（构造函数、其他 `StartingAsync`、`ValidateOnStart` 时尚未推进）；应用失败由就绪检查暴露；注册期一次性读取配置看不到宿主设置；值只在宿主设置里的必填项不用 `ValidateOnStart`（会在推进前用部署配置中止启动），校验写进 `BindOption` 绑定的选项验证器、消费时经 `IOptionsMonitor<T>` 读取。

## 2. 方案

- `HostSettingStartupService` 改为 `IHostedLifecycleService`，在 `StartingAsync` 应用（.NET 8 起 `StartingAsync` 先于所有托管服务的 `StartAsync`，与登记顺序无关）；`StartAsync` 等其余阶段为空。未 `UseHostSettings()` 的检查保留在 `StartingAsync`。框架已有同类：`UnitOfWorkWeavingCheck`、`OperationRecordLoggingStartupCheck`。
- 就绪状态锁存在配置源 `HostSettingsConfigurationProvider.HasApplied`：接受一组（换上并通过校验，或与当前生效组相同——含首次即为空覆盖）时置位；只命中上次被拒的一组、整组被拒、宿主作用域不可达都不置位。置位后不再清除。
- 健康检查 `HostSettingsHealthCheck` 为 internal，经注册入口 `IHealthChecksBuilder.AddHostSettings(string name = "host-settings", IEnumerable<string>? tags = null)` 用工厂构造；未接受过返回登记的失败状态（默认 Unhealthy）。Hosting 包加 `Microsoft.Extensions.Diagnostics.HealthChecks` 引用。
- 模板：Api `Program.cs` 紧跟 `AddMyProjectHostSettings` 登记 `builder.Services.AddHealthChecks().AddHostSettings(tags: ["ready"])`（无条件）。
- 文档 `framework/docs/components/settings.md`：注册节补启动时序与就绪检查示例；实现行为「三处推进」改为 `StartingAsync`、补就绪语义；注意事项补读取边界与 `ValidateOnStart`、注册期读取两条；接口参考加健康检查入口。

### 2.1 不采纳

- 启动期有限重试与退避、区分「库未迁移」：周期刷新 30 秒已是重试，就绪检查让失败可见；区分未迁移要按数据库提供程序识别异常，成本高于收益。
- `IHostSettingsState.WhenAppliedAsync` 并让 ServiceAuth 取令牌时等待：启动时序修好后竞态消失；失败场景由就绪检查暴露。让 ServiceAuth 依赖设置组件属于过度耦合。
- 按绑定检查必填项为空：绑定不携带必填语义，必填校验属于各 Options 的验证（`ValidateOnStart` 或验证器），文档写明。

## 3. 计划

1. 框架：启动服务改生命周期、配置源锁存、健康检查与注册入口、文档；测试：先登记的托管服务在 `StartAsync` 读到设置值、启动读取失败 Unhealthy 后应用成功转 Healthy、空库 Healthy、首组被拒的三段。
2. 模板：Api 登记就绪检查；集成测试断言 `host-settings` 带 `ready` 标签、现有就绪端点 200 证明接线后为 Healthy。
3. 静态闸门；Codex 代码审查；一个 PR；回执下游。

## 4. 结果

- 按 §2 实施。方案审查后的修正：就绪锁存放在配置源而非独立状态单例；首次整组被拒、命中被拒缓存不算就绪；库未迁移的验收落在框架层（模板有迁移门槛）；`ValidateOnStart` 的边界写进文档。
- 代码审查后补：`Apply` 在重载或绑定抛出非校验异常时换回上一组再重抛，否则同值重试会命中"与当前组相同"被当成已就绪；随包示例的健康检查登记移到 `Build()` 之前。
- 验证：Settings 测试 238（新增 5 条；`StartingAsync` 改回 `StartAsync`、被拒缓存命中置位、异常不换回三处变异各使对应用例失败）；identity-all-features 集成测试中 Health 与 Setting 相关 77 条通过（就绪端点 200 证明接线后为 Healthy）；静态闸门 52 道。
- Codex：方案一轮（4 项均采纳）、代码两轮（第二轮通过）。
