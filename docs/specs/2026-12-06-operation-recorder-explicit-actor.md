# 成功记录可显式指定操作人

状态：已完成 · 风险档：中 · 关联：[自证类动作成功时操作人一律取目标](2026-12-06-self-proving-actor.md)

## 1. 需求

来源：下游身份服务 R68 回执（2026-12-06，Identity !351）。待完成登录的第二步里，用户首次登记 TOTP 或通行密钥，请求是匿名的；这两条记录的目标是新登记的因子（不是账号），`targetIsActor` 用不上，操作人落成"匿名"，本人在"我的记录"里也看不到。下游现在只在写记录那一行用 `ICurrentPrincipalAccessor.Change` 临时换成由账号构造的最小主体来署名，并建议框架给 `RecordSucceededAsync` 增加显式指定操作人的参数。用户 2026-12-06 决定要做。

同类场景：调用方知道"谁做的"，但请求主体不是这个人或没有主体，例如后台作业代用户执行的一步、匿名链路里已被业务凭据证实的人、消息消费者按消息里的发起人署名。临时切换主体能凑出来，但它同时改变了这段代码里所有读当前用户的地方，只为写一条记录不该付这个代价。

验收：

- Given 匿名请求、显式传入操作人（标识、名字、所属租户），When 记成功，Then 记录的操作人标识、名字、所属租户取传入值，不记模拟信息。
- Given 已认证请求（带模拟信息）、显式传入另一个操作人，Then 操作人取传入值，不记模拟信息。
- Given 显式传入的操作人就是请求主体本人（标识与所属租户都相同），Then 模拟信息仍取自主体；标识相同、所属租户不同时不记模拟信息。
- Given 传入 `default(OperationActor)` 或空白标识，Then 写入前抛 `ArgumentException`。
- Given 动作标了 `targetIsActor` 且有目标，同时显式传入操作人，Then 以显式传入为准（调用方的明确意图优先于定义上的推断）。
- Given 不传操作人，Then 行为与现在完全一致（现有测试全部不改仍通过）。
- 失败记录不提供该参数（失败时"谁"本就未被证实）。

## 2. 方案

### 2.1 公共 API

- 新增只读值类型 `OperationActor`（`Leistd.OperationRecords.Models`，与 `OperationTarget` 并列，同样的写法）：构造参数 `(string id, string? name, Guid? tenantId)`，三个只读 getter；空白 `Name` 收敛为 `null`；`TenantId = null` 表示宿主操作人，原样写入 `ActorTenantId`。不用位置式 `record struct`（合成的 `init` 允许 `with` 改值）。
- `IOperationRecorder` 增加重载，原方法签名不动：

  ```csharp
  Task RecordSucceededAsync(
      string action,
      OperationTarget target,
      OperationActor actor,
      string authorizationBasis,
      CancellationToken cancellationToken = default);
  ```

  `actor` 放在 `target` 之后、`authorizationBasis` 之前：两个业务模型相邻，令牌仍在末尾；旧调用 `(action, target, basis, default)` 第三个实参是 `string`，不会与新重载歧义。
- 校验只在这个入口做一次：`ArgumentException.ThrowIfNullOrWhiteSpace(actor.Id, nameof(actor))`，覆盖 `default(OperationActor)` 与空白标识。
- 兼容性：保留原成员，现有调用源码与二进制都不受影响；但接口新增抽象成员，宿主自定义实现与装饰器必须补齐——按开发规范 §6.3 属破坏性变更，提交用 `!` 并在 `BREAKING CHANGE:` 脚注写迁移动作（装饰器转发新重载）。

### 2.2 实现

- 两个公共入口走同一条内部成功写入路径，`Create` 增加可空的显式操作人入参；有值时：
  - `ActorId`、`ActorName`、`ActorTenantId` 取传入值，不再走 `targetIsActor` 推断；
  - 模拟信息仅在请求已认证且 `currentUser.SubjectId == actor.Id && currentUser.TenantId == actor.TenantId` 时取自主体，否则为空。
- 记录所在租户、可见性检查、链路、截断告警、事务边界与现有成功路径相同；推断路径与失败路径行为不变。查询投影 `ActorIsTarget` 不改（按已存的操作人与目标标识计算，显式传入不同标识时为 false）。

### 2.3 文档与消费者

- XML：新重载与 `OperationActor` 写清优先级「显式 > 自证类推断 > 请求主体」与模拟信息规则；`IOperationActionDefinitionContext.Add` 的 `targetIsActor` 注释由「一律取目标」改为「未显式指定操作人时取目标」。
- `framework/docs/components/operation-records.md`：公共表面加一行；「实现行为」操作人一段补优先级，说明只为署名时用显式操作人，需要租户与链路时仍用 `IAmbientContext.Begin(principal)`。
- 实现方同步（各自保留原有门闩、故障注入或不支持成功写入的约定，新重载按同一约定处理）：框架 `TestDoubles.PassThroughRecorder`；模板 `AuthorizationAndAuditingTests.RoleDeletionRecordFails`、`CredentialConcurrencyTests.LoginRecorderGate`、`TwoFactorTests.Recorder`、`TenantAdminRestoreTests.PausingRecorder`、`ResourceAdminBootstrapTests.PausingRecorder`、`UserCreatedWebhookTests.FailingRecorder`。模板业务调用继续走原入口。
- 下游：框架发布后 Identity 删掉 `PendingEnrollmentActorAsync` 的主体切换，改调新重载（回执注明）。

### 2.4 未选方案

- 让下游把这两条记录的目标改成账号并标 `targetIsActor`（模板的写法）：能署名，但丢掉"登记的是哪一个因子"这层信息，且只解决这一处；后台作业代用户署名仍要切主体。
- 只在文档里推荐 `ICurrentPrincipalAccessor.Change`：副作用面大（这段代码内所有读当前用户处都变了），这正是下游要删的写法。

## 3. 计划

1. Core：`OperationActor`、接口重载、`OperationRecorder` 共用写入路径；XML（含 `targetIsActor` 注释）。
2. 框架测试：按 §1 验收逐条加用例（含 default/空白标识、同标识异租户），`PassThroughRecorder` 补重载。
3. 随包文档 `operation-records.md`。
4. 模板六个替身/装饰器补重载；定向生成 `identity-all-features`、`webhooks`、`resource-capabilities-04` 编译并跑相关集成测试。
5. 打包到 `.tmp/local-feed`，核对 XML 与文档；用隔离包消费者经 DI 取 `IOperationRecorder` 实际调用新重载，验证匿名请求保留因子目标并以所属租户内的本人署名。
6. 一个 PR、推送一次；提交 `feat(operation-records)!:` 带 `BREAKING CHANGE:` 脚注。

## 4. 结果

交付：

- Core：新增 `Models/OperationActor`（只读值类型，空白名字收敛为 `null`）；`IOperationRecorder` 增加 `RecordSucceededAsync(action, target, actor, authorizationBasis, ct)`；`OperationRecorder` 两入口共用 `RecordSucceededCoreAsync`，显式入口用 `ArgumentException.ThrowIfNullOrWhiteSpace(actor.Id, nameof(actor))` 校验一次；`Create` 显式操作人分支只在已认证且标识与所属租户都相同时保留模拟信息，推断路径与失败路径不变。XML 写明优先级与模拟信息规则，`targetIsActor` 注释改为「未显式指定操作人时」。
- 框架测试：`OperationRecordingTests` 新增 6 个用例（匿名署名、他人不记模拟、本人保留模拟、同标识异租户不记模拟、显式优先于自证类推断、`default`/空串/空白抛 `ArgumentException` 且参数名为 `actor`）；`PassThroughRecorder` 补重载（同样 `NotSupportedException`）。
- 随包文档 `operation-records.md`：接口参考加新重载与 `OperationActor` 两行，`targetIsActor` 行去掉「一律」；「实现行为」补优先级、模拟信息规则与显式署名/环境上下文的取舍。
- 模板六个装饰器/替身补重载，各自沿用原门闩、暂停或故障注入逻辑并转发新重载；模板业务调用不变。

验证（本机串行）：

- `dotnet test framework/tests/components/operation-records/Leistd.OperationRecords.Tests`：269 通过；`scripts/check-test-names.py` 通过。
- 变异核对：去掉校验并不传显式操作人 → 新增 8 例（含 3 个数据行）全部失败；只去掉所属租户比较 → 同标识异租户用例失败；恢复后 `--no-incremental` 重建，269 通过。
- `pwsh framework/build/pack-local-feed.ps1`：82 个包 `2.0.2-local.20261206130304`；包内 XML 含 `OperationActor` 类型、构造与三个属性及新重载，随包文档含 `OperationActor`；`test-package-consumption.ps1 -PackageIds` 四个 OperationRecords 包通过。
- 隔离消费者（`.tmp/operation-actor/consumer`，独立 NuGet 配置与包目录）经 DI 取 `IOperationRecorder`，匿名请求在租户上下文里调用新重载：目标保留为因子、操作人标识/名字/所属租户取传入值、记录租户为当前租户、无模拟信息。
- 模板工作区（候选包同上）：`identity-all-features` 四个测试类 87 通过；`webhooks` 的 `UserCreatedWebhookTests` 1 通过；`resource-capabilities-04` 的 `ResourceAdminBootstrapTests` 15 通过。

未执行：全量生成矩阵与 full 档交叉形态交给 PR CI；doc 片段编译因 `-PackageIds` 收窄未跑，由 CI 包消费检查覆盖；提交与推送由用户执行。
