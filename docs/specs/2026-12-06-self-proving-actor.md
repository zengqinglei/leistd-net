# 自证类动作成功时操作人一律取目标

状态：已完成 · 风险档：中 · 关联：

## 1. 需求

来源：下游身份服务回执（2026-12-06）指出，两步登录第二步与同一浏览器换人登录时，请求里可能残留另一个人的会话。核实模板后确认同样存在：模板登录端点 `[AllowAnonymous]`，默认认证仍按会话 Cookie 建立请求主体，框架 `OperationRecorder` 只在匿名请求里对 `targetIsActor` 取目标，于是 A 的会话还在时 B 登录，「登录成功」记成 A 做的（错记，比显示标识更糟）。下游此前另一处现象（第二步以只带标识的待完成主体为当前用户，操作人显示 GUID）也属同一根因。用户 2026-12-06 决定在框架层修复，并随 CI 改动同一个 PR 合入。

要求：标了 `targetIsActor` 的动作成功时，操作人标识与名字一律取目标；请求主体就是目标本人时所属租户与模拟信息仍取自主体，否则所属租户取请求的租户上下文、不记模拟信息；自证类动作失败时行为不变；没有目标（`-`）时不适用。

验收：

- Given 匿名请求里自证类动作成功，Then 操作人为目标、所属租户为请求上下文（框架单测，锁住原有行为）。
- Given 请求带着另一个人的会话（含其模拟信息），When 自证类动作成功，Then 操作人为目标、所属租户为请求上下文、无模拟信息（框架单测；改前失败）。
- Given 主体就是目标本人但不带名字，Then 名字取目标，所属租户与模拟信息取自主体（框架单测；改前失败）。
- Given 已认证请求里自证类动作失败，Then 操作人仍是请求主体（框架单测）。
- Given 模板里管理员会话未退出时同一客户端用另一用户登录，Then 两条「登录成功」都写本人名字（模板集成测试 `Login_success_over_another_persons_session_records_the_new_person`；用改前的框架包失败，两条中一条记成管理员）。

方案：只改 `OperationRecorder.Create` 的操作人、所属租户与模拟信息三处取值；`targetIsActor` 的契约说明与随包文档同步。下游的动作定义无需改动即得到正确操作人。

## 4. 结果

### 实际交付

- `OperationRecorder`：自证类动作成功即以目标为操作人；所属租户与模拟信息只在请求主体就是目标时取自主体。
- 框架单测新增 4 条（`OperationRecordingTests` 中 `self_proving` 相关），模板集成测试新增 1 条；`IOperationActionDefinitionContext.Add` 的 `targetIsActor` XML 注释与 `framework/docs/components/operation-records.md` 同步。

### 验证

- 框架 `Leistd.OperationRecords.Tests` 261 项通过；换回改前的记录器时新增的两条行为用例失败。
- 模板 identity-all-features：改前框架包（2.0.2-local.20261205153655）新用例失败（期望 2、实际 1），修复后的包（2.0.2-local.20261205165626）两步验证、登录记录与操作记录相关 31 项通过。
