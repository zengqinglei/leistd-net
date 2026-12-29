# 业务项目绕开的五处缺口：远端错误、事件排序、进程级共享设置、连接名与数值列

状态：已完成 · 风险档：中 · 关联：[本主题 PR](https://github.com/zengqinglei/leistd-net/pulls?q=is%3Apr+head%3Azengqinglei%2Fframework-gaps-20261229)

## 1. 需求

业务项目 2026-12-29 反馈五处缺口，各仓都已自行绕开。逐条核对源码后全部属实，全部采纳：

| # | 缺口 | 现状 |
| --- | --- | --- |
| 1 | 返回 `ApiResponse<T>` 的 Refit 客户端读不到失败原因 | 错误工厂产出 `RemoteServiceException`，Refit 只把 `ApiException` 存进 `Error`，其他类型被丢弃 |
| 2 | 分布式事件列表不能按最近修改时间排序 | 三个列表固定按 Id 倒序，端点不绑定 `sorting` |
| 3 | 进程级设置不能共享给另一个进程 | 定义校验拒绝 `SettingScopes.Host` 与 `IsShared` 并用 |
| 4 | 资源服务列不出租户登记的一类连接名 | 机器端点都要先给出确切的名字 |
| 5 | 没有靠右、等宽数字、参与分余量的列类型 | 靠右的类型都不放大，`metric` 放大但居中 |

不改的既有决定：`Task<T>` 抛 `RemoteServiceException`；`ITenantConnectionConfigurationStore` 不下发租户的完整连接清单；列的对齐只由类型决定、零散数字列不放大（`2026-12-15-table-column-widths.md` §4）。`2026-11-09-shared-settings.md` 当时把进程级设置排除在共享之外，理由是没有租户维度，本文改为只随宿主段下发。

验收：

- Given 客户端按 `ServiceClientRefitSettings.Create()` 注册；When 返回 `ApiResponse<T>`、`IApiResponse<T>` 或 `IApiResponse` 的方法遇到 404（JSON 或 problem+json）；Then 不抛异常，`GetRemoteError()` 给出状态、错误码、远端 traceId，`Error.Content` 是响应原文。`Task<T>` 仍抛 `RemoteServiceException`。
- Given 三条死信，Id 顺序与等待顺序相反；When 每页一条按 `lastModificationTime asc` 翻页；Then 等得最久的在第一页，同一时刻按 Id 升序，不重不漏；不传排序时仍按 Id 倒序。其他排序表达式返回 400。
- Given 进程级设置标了 `IsShared`；When 机器主体读 `host` 段；Then 有宿主值用它、没有用代码默认值。租户段的响应不含它。使用方以 `AddHost` 声明后，在任何租户下都读宿主那一份，也不告警「对方没有共享」。机密设置仍不能共享。
- Given 租户登记了 `mirror-a`、`mirror-b`、`billing`；When 以前缀 `mirror-` 读取；Then 只回前两个名字，不含连接串。前缀缺失或非法返回 400；租户不存在返回 404，远端客户端读成 `null`。
- Given 一列维度加三列 `figure`；When 容器变宽；Then 三列等宽分余量，维度列到 480 后余量全给数值列；数字靠右、等宽。

## 2. 方案

- **远端错误**：错误工厂从请求选项取接口与方法名，查出方法是否返回响应包装（结果缓存）。是则产出一个内层为 `RemoteServiceException` 的 `ApiException` 派生类型，否则照旧。`GetRemoteError()` 取内层。不用 `ApiException.Create`：problem+json 时它换成 `ValidationApiException` 并丢掉内层异常。请求选项里没有参数类型，同名重载混用两种返回形态时保持现状，写进文档。
- **事件排序**：只开放 `lastModificationTime` 的升、降序，三张表都已有 `(Status, LastModificationTime)` 索引，不加迁移。不引入动态排序库；不认识的表达式报错，不静默忽略。
- **进程级共享**：白名单仍是定义上的 `IsShared` 加端点策略。进程级值只在 `host` 段下发，避免每个租户的响应都带一份。使用方用 `AddHost` 显式声明，读取器因此知道该向哪一段要。
- **连接名**：`GET names/{tenantId}?prefix=` 沿用 `RuntimeReadPolicy`，该策略本就能按名字取到连接串，单列一档没有收益。前缀必填，资源服务只问自己约定的那一类。读取接口是单独的 `ITenantConnectionNameDirectory`，本地与远端形态都注册；供配置页使用，不缓存。
- **列类型**：新增 `figure`（下限 128、权重 1、靠右、等宽数字）。下限可在展开后改 `minSize`，对齐仍由类型决定。模板现有页面都不使用它，界面不变。

兼容：`ITenantConnectionManagementService` 新增 `GetNameListAsync`，自行实现该接口的宿主要补上，按破坏性变更提交。其余为新增，默认行为不变。回滚即还原本 PR。

## 3. 计划

1. 框架四条各带测试，同步随包文档。
2. 模板列类型、规则与用例；`measure-template-read-cost.py --check` 通过。
3. 四个组件测试项目、生成场景的前端用例与 lint、整套静态闸门；独立审查；PR CI；框架 beta。

不做：收件箱与发件箱按其他字段排序；共享机密设置；连接名清单缓存。

## 4. 结果

五条全部按 §2 交付，随包文档与模板规则已同步。四个组件测试项目、受影响的前端用例与 lint、整套静态闸门通过；独立审查通过，采纳了补调 Refit 的 `ExceptionRedactor` 与四处注释、文档补漏。

未在真实 PostgreSQL 上看排序的执行计划：不带状态筛选时用不上现有索引，按保留期内的数据量可以接受。生成场景的完整矩阵与包消费由 PR CI 承担。
