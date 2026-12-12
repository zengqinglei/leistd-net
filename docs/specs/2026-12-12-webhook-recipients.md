# Webhook 接收方范围

状态：已完成 · 风险档：高（公共 API、实体与迁移、授权边界）

## 1. 需求

### 问题

`IWebhookPublisher.PublishAsync(eventType, data)` 在当前租户（宿主上下文为宿主）内按事件类型匹配全部启用订阅。未启用多租户、或同一租户内有多个对接方的系统里，对接方 A、B 订阅同一类型时都会收到对方的事件；靠载荷里的归属让接收端过滤时数据已经发出。业界多接收方 webhook 服务（如 Svix 的 Application、Stripe Connect 的账户）都在订阅上记录归属、按归属定向投递。

### 目标

- 在现有租户边界之内增加可选的**接收方**维度：订阅可归属某个接收方，发布可定向某个接收方。
- 定向投递沿用现有的事务内持久化、签名、重试、重放与投递记录，不另起管道。
- 管理用例（订阅、测试、日志、统计、重发）只作用于调用方被授权的接收方。

### 非目标

- 框架不建模接收方本身（业务方、OAuth 客户端、账户），只存宿主给出的不透明标识。
- 不提供跨接收方的汇总视图；平台管理员查看某接收方的数据由宿主切换范围实现。
- 不支持订阅转移归属；改归属即删除后重建。

### 验收标准

| # | Given | When | Then | 覆盖 |
| --- | --- | --- | --- | --- |
| 1 | A、B 各订阅 `account.updated`，平台订阅 `*` | 定向 A 发布 `account.updated` | 只有 A 的订阅产生投递 | 发布器集成测试 |
| 2 | A 订阅 `*` | 普通发布平台事件 | 只匹配无接收方的平台订阅 | 发布器集成测试 |
| 3 | 定向发布的接收方为空白 | 调用 | 抛 `ArgumentException`，不产生事件与投递 | 发布器单测 |
| 4 | 定向 A 且给出候选订阅 ID 集合，集合只含 B 的订阅或为空 | 发布 | 只记事件、不产生投递 | 发布器集成测试 |
| 5 | A 的投递待重试，订阅随后被停用或删除 | 自动重试、手动重发 | 不发送，停用终止待投递记录，删除连带移除投递和尝试 | 投递处理器测试 |
| 6 | 管理范围为 B | 读取、修改、测试、重发 A 的订阅或投递 | 按不存在处理（404），列表与统计不含 A 的数据 | 管理服务测试 |
| 7 | 管理范围为 A | 创建订阅 | 订阅归属 A；更新请求不能改归属 | 管理服务测试 |
| 8 | 未注册接收方范围的既有宿主 | 升级后照常使用 | 行为不变：全部订阅为平台订阅 | 现有测试全量通过 |

## 2. 方案

### 数据

- `WebhookSubscription.Recipient`（`string?`，≤128，创建后不可改）：`null` 为平台订阅。
- `WebhookEvent.Recipient`（`string?`，≤128）：发布时固化，供统计按范围筛选与追溯。投递日志经订阅判定归属，不在投递上重复存储。
- 订阅表索引 `(TenantId, Recipient)` 供管理查询；发布查询沿用现有过滤并加 `Recipient` 等值条件。
- 新增迁移由消费方生成（与 `TenantDomainRecord` 相同的升级说明方式）。

### 发布

- `IWebhookPublisher.PublishAsync(eventType, data, ct)` 语义收窄为**只匹配平台订阅**（`Recipient == null`）。未用接收方的宿主所有订阅都是平台订阅，行为不变。
- 新增 `PublishToRecipientAsync(string recipient, string eventType, object? data, IReadOnlyCollection<Guid>? subscriptionIds = null, CancellationToken ct = default)`：
  - 只匹配同租户、同接收方、启用且订阅了该类型（含 `*`）的订阅；
  - `subscriptionIds` 非空时再与之取交集，空集合即不投递（业务方按频道、品种等二次筛选的入口，框架不理解这些维度）；
  - 接收方空白抛 `ArgumentException`，超过 128 字符抛 `ArgumentOutOfRangeException`；无匹配只记事件，任何情况都不回退到广播。
- 授权（某账户归哪个接收方、该接收方是否有效）由业务在调用前判定，框架只执行“同范围、同接收方”的匹配。

### 重试与重发

订阅归属不可改，投递处理器发送前已复核订阅存在且启用，因此“重试前复核归属”由不可变性保证，不新增检查。

### 管理范围

- Core 新增 `IWebhookRecipientScope`（作用域服务，`string? Recipient { get; }`），默认实现返回 `null`（平台）。宿主按认证客户端注册自己的实现。
- `IWebhookManagementService` 与 `IWebhookDeliveryReader` 的订阅和投递读写限定在当前接收方范围；创建订阅时写入当前范围。范围外的资源按不存在处理（按 ID 操作返回 404，列表与统计筛选无匹配）。事件类型目录由宿主统一声明。
- `Leistd.Webhooks.AspNetCore/Endpoints/WebhookEndpoints.cs` 使用固定端点名，同一应用映射一次。宿主可用授权策略和范围实现开放自助管理，另一路径可自建端点调用管理服务。
- `WebhookSubscriptionChangedEvent` 增加 `Recipient`。

### 文档

`framework/docs/components/webhooks.md` 增“接收方范围”一节：定向发布、候选集合、管理范围注册、迁移；`IWebhookPublisher` 的 XML 注释写明普通发布只投平台订阅。

### 版本

公共接口新增成员、`PublishAsync` 只匹配平台订阅、实体新增列需迁移，按 `feat!` 处理。升级须为 webhook 表生成并应用迁移，自实现 `IWebhookPublisher` 的宿主须补定向发布方法。`Leistd.Webhooks.Core/Stores/IWebhookManagementStore.cs` 是内部契约。

回滚时先停止定向发布并移除接收方订阅。旧版发布器会匹配同租户下所有启用订阅，直接回退会让定向订阅收到平台事件。

## 3. 计划

1. 实体、配置与索引；发布器两个入口与候选集合；发布器与处理器测试（验收 1–5）。
2. `IWebhookRecipientScope`、管理服务与读取器按范围过滤、变更事件字段；管理服务测试（验收 6–7）。
3. 模板：为 Identity 和 Resource 补正式增量迁移与快照，按 Webhook 开关裁剪；验证全档生成和 PostgreSQL 投递、管理隔离。
4. 随包文档与 XML 注释；打包、隔离消费；送审、PR、CI。

## 4. 结果

已交付平台与接收方隔离、候选订阅筛选、管理范围、统计过滤及订阅变更事件的接收方标识。Identity 与 Resource 模板均追加 `AddWebhookRecipients` 迁移，保留原迁移历史。

验收 1–7 由 `WebhookRecipientScopeTests` 覆盖，验收 8 由既有 Webhook 测试和默认注册断言覆盖。全档生成确认可选迁移随开关裁剪。全功能 Identity 实例在 PostgreSQL 应用迁移后，平台事件和定向事件各到达对应接收端，跨范围订阅与投递详情均返回 404。

已按实际端点命名与存储接口可见性修正自助管理和升级说明。现行契约见[组件文档](../../framework/docs/components/webhooks.md#接收方范围)及发布、管理和统计接口的 XML 注释。
