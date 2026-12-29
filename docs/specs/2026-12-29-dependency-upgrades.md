# 第三方依赖升级：Refit 18 安全修复、后端小版本、Angular 22.3 补丁与 Spartan 1.11.3

状态：已完成 · 风险档：高 · 关联：Dependabot PR #429；前一轮见 [2026-11-19](2026-11-19-dependency-upgrades.md)

## 1. 需求

### 背景

PR #429 只覆盖 NuGet 的 12 个小版本。按[依赖更新](../framework/versioning.md#依赖更新)，前端不由 Dependabot 更新，大版本靠人工盘点。2026-12-29 对 82 个 NuGet 包、55 个 npm 包和 10 个 Actions 核对了官方源，得到 #429 之外的三点：

- **Refit 17.1 受三条公告影响，18.2.1 全部修复，17.x 没有补丁版。** 公告只发布在 Refit 仓库，尚未进入 GitHub 全局公告库，因此定时漏洞扫描不会报警。
- **MailKit 在 #429 生成后又发了 5.2.1**，含 SMTP 认证的安全修复。
- **前端积压 37 个包**，其中 Spartan 1.11.3 只改 hover-card，模板没有这个组件。

| Refit 公告 | 等级 | 本仓是否涉及 |
| --- | --- | --- |
| [GHSA-9j67-h845-c745](https://github.com/reactiveui/refit/security/advisories/GHSA-9j67-h845-c745)：路由参数为 `.`、`..` 时请求改到同主机的其他路径 | 中 | 涉及。资源服务形态把请求头 `X-Workspace` 的值传入 `by-name/{name}`；主机不变，且目标是机器接口，实际影响小 |
| [GHSA-6c3c-gqqg-3w6c](https://github.com/reactiveui/refit/security/advisories/GHSA-6c3c-gqqg-3w6c)：根级 catch-all 路由可改到其他主机 | 高 | 框架与模板没有这种路由；下游可能有 |
| [GHSA-mrw5-f9mv-7w4v](https://github.com/reactiveui/refit/security/advisories/GHSA-mrw5-f9mv-7w4v)：分页重定向绕过来源限制 | 中 | 未使用 Refit 分页 |

### 范围（一个 PR，取代 #429）

| 编号 | 内容 | 交付面 |
| --- | --- | --- |
| U1 | Refit 四个包 17.1.0 → 18.2.1 | 框架、模板后端 |
| U2 | #429 的全部小版本，其中 MailKit 改取 5.2.1：RabbitMQ.Client 7.3.1、Mapster 10.0.16、StackExchange.Redis 3.6.0、SourceLink 10.0.405、Test.Sdk 18.13.0、System.Linq.Dynamic.Core 1.8.2、OpenTelemetry 五个包 1.22.0 | 框架、模板后端 |
| U3 | Angular 22.3.4（build、cli 22.3.2，cdk 22.3.5）与其余前端小版本；开发工具 `stylelint-order` 8 → 9 | 模板前端 |
| U4 | Spartan brain、cli、MCP 1.11.2 → 1.11.3；`@tanstack/charts`、`@tanstack/angular-charts` 1.5.0 → 1.6.1 | 模板前端、两份 Spartan Skill、`.mcp.json` |
| U5 | 常驻文档：工具链公告表、图表版本规则、大版本盘点时机 | 仓库与模板文档 |
| U6 | 修复登录趋势图悬停时将同一时段的失败告警数误报为 0 的问题 | 模板前端工作台 |

### 本轮不升

| 项目 | 理由 | 何时再看 |
| --- | --- | --- |
| .NET 11 全列（含 EF Core、Npgsql 11、`AspNet.Security.OAuth.GitHub` 11、前端 `@microsoft/signalr` 11） | Npgsql 11 已出正式版，上一轮的阻碍已消除；但 EF Core 11 只支持 .NET 11，会强制全部下游换运行时。.NET 11 是 STS，与 .NET 10 LTS 同在 2028-11-14 停止支持，升级不延长支持期 | 需要 .NET 11 的具体能力时单独立项 |
| TypeScript 7 | Angular 22.3 要求 `>=6.0 <6.1` | Angular 放宽时 |
| `@fontsource/geist`、`geist-mono` 6 | 2026-12-27 刚发布，字体分片与字符范围重排，没有需要的修复 | 下一轮 |

GitHub Actions 按大版本标签引用，都已是最新大版本。

### 约束

- 公共 API 与服务客户端的 JSON 线格式不变，沿用上一轮约束。
- 不用 `--force`、`--legacy-peer-deps`；两套 package 与锁文件成对更新。
- Spartan 定制登记表逐项保留：上游 #1900、#1959、#1915、#1866、#1870 与 PR #1851 都仍未关闭。

### 验收标准

| 编号 | Given / When / Then |
| --- | --- |
| AC1 路由参数 | Given 字符串路由参数的 Refit 客户端；When 传入 `.` 或 `..`；Then 请求不发出。框架测试覆盖，升级前该用例失败 |
| AC2 响应超时 | Given 响应头已到、响应体停住；When 超过 `ResponseBodyTimeout`；Then 归为远端超时，不当成调用方取消。框架测试覆盖 |
| AC3 线格式 | Given 现有序列化与错误还原用例；When 跑服务客户端全部测试；Then 不改断言即通过，含 `Task<T>` 抛 `RemoteServiceException`、`ApiResponse<T>` 经 `GetRemoteError` 读取两种形态 |
| AC4 邮件 | When 跑邮件组件全部测试（含 SMTP 协议）；Then 通过；收件地址缺少域名时在发送前失败，与 MimeKit 5.1 起的默认行为一致 |
| AC5 一致 | Given 两份 `Directory.Packages.props`；Then 共有包版本一致，生成项目还原无 NU1605 |
| AC6 前端 | Given 默认与本地化两套前端；When 严格安装、生产审计、lint、构建、完整 `ng test`；Then 全部通过，锁文件里只有一份 `vite` |
| AC7 Spartan | When 跑 healthcheck 与定制登记闸门；Then 通过，helm 源码无改动 |
| AC8 图表 | Given 工作台在同一时段有成功登录和失败告警，When 用相同数据和视口对比升级前后的有头浏览器截图，Then 图形、坐标轴和配色一致。修复后悬停时两条线各有一个焦点标记，提示中的两项计数与该时段的数据一致 |

## 2. 方案

**一个 PR，不先合 #429。** 先合它再做其余部分会发两次 beta、通知两次下游，而 MailKit 还要再升一次。#429 在本 PR 合入后关闭。前端若遇到短期解不开的阻塞，把 U1、U2 拆出来先合，不让安全修复等前端。

**基于 PR #435 合入后的 develop。** #435 刚改过 `ServiceClientRefitSettings` 和 Refit 错误还原，新增的 `ApiResponse<T>` 错误还原依赖 Refit 的 `ApiException` 与请求选项，是本次 Refit 升级的重点回归面。

- **Refit 18**：依据官方[迁移指南](https://github.com/reactiveui/refit/blob/main/docs/breaking-changes.md#v18xx)。响应体 16 MiB、流式单帧 1 MiB、响应体 100 秒这三个新默认值直接采用，不包一层自己的配置；在 `framework/docs/components/service-client.md` 写明默认值，以及大文件应返回 `HttpResponseMessage` 或 `Stream`。`ApiException.Content` 起只保留前 65,536 个字符，文档里「`Content` 为响应原文」一句随之更正；远端错误的解析不能依赖被截断的内容。
- **StackExchange.Redis 3.6**：新分析器 SER309 在记录连接配置文本时告警，会被警告当错误的构建拦下。#429 的 CI 已通过，本仓没有触发；下游通知里提示。
- **RabbitMQ.Client 7.3.1**：行为变化集中在 `ConnectionFactory.Endpoint` 与追踪传播器，框架没有使用这些入口。
- **前端锁文件**：保留 `@napi-rs/wasm-runtime` 1.2.5 的定向覆盖。试解析确认 Angular 22.3.2 仍带 `oxc-parser` 0.158.0，去掉覆盖会 ERESOLVE。整份重新解析会得到两份 vite（构建用 8.3.8、Vitest 用 8.4.6），因此把 vite 收敛到 `@angular/build` 精确要求的 8.3.8。
- **图表**：规范要求图表包跟随 Spartan CLI 的版本（1.11.3 仍写 0.16.0），而上一轮已有意升到 1.x，两者矛盾。规则改为：图表包可以先于 CLI 升级，条件是适配层编译通过且截图对比一致。
- **公告表**：现有三条（`braces`、`undici`、`picomatch`）在当前锁文件的审计里已不再报，删除；按升级后的实际审计结果重写。试解析的结果是生产依赖零公告，工具链的 critical（`cross-spawn`）随锁文件更新消除，余下的由 Spartan CLI、Transloco 工具与 Angular 构建链引入。
- **大版本盘点时机**：`versioning.md` 补一句，处理 Dependabot 的依赖 PR 时一并核对大版本、前端依赖，以及直接依赖仓库里的安全公告。本轮的 Refit 公告说明只看扫描结果会漏。

**发版与下游**：合入 develop 后发 beta，下限随之提高。下游直接引用 Refit 的项目要同时升到 18.2.1，否则还原报 NU1605。包在 nuget.org 全部可查后再通知。模板部分随下次 develop → main 发布。

## 3. 计划

| 顺序 | 任务 | 产物 | 验证 |
| --- | --- | --- | --- |
| 1 | 从含 #435 的最新 develop 开始，重查一次最新版本 | 确定的版本清单 | 官方源查询 |
| 2 | U1、U2 | 两份 `Directory.Packages.props`、AC1 与 AC2 的测试、服务客户端文档 | 框架全部测试、包内容与隔离消费、含服务客户端与工作区的生成形态 |
| 3 | U3、U4（与 2 并行） | 两套 package 与锁文件、`.mcp.json`、两份 Skill | AC6–AC8，全部形态生成与 Prettier |
| 4 | U5 | 常驻文档 | `check-all` |
| 5 | 代码审查，PR 全量 CI，合入，关闭 #429 | PR | CI 全绿 |
| 6 | 核对 beta 与 nuget.org，通知下游 | 升级说明 | 逐包查询 |

步骤 2、3 的全量测试放 worker-01，两套前端串行构建。

**回退**：U1、U2、U3+U4、U6 各一个提交，可单独还原。

## 4. 结果

本轮覆盖 #429 的全部小版本，MailKit 取 5.2.1，Refit 四个包升至 18.2.1。两份中央清单中 19 个共有包版本一致。框架 32 个测试项目合计 3,138 例通过，含在真实 RabbitMQ 和 Kafka 上单独补跑的 11 例。82 个候选包通过内容检查和隔离消费。包含工作区和服务客户端的 Resource 项目从候选源还原，未出现 NU1605，Release 构建和 559 个后端用例通过。

- 服务客户端 242 例通过。路由点段用例在 17.1.0 上失败，升级后两种输入均在请求发出前被拒绝。响应体停滞时调用方令牌保持有效，故障分类为超时。11 个序列化用例及两种远端错误还原路径的原有断言均通过。
- 自建的 `RemoteApiException` 需自行应用 Refit 的长度上限。远端错误先完整解析，再截取 `Content`，最后执行脱敏。默认上限之后的错误码和追踪标识仍可通过 `GetRemoteError()` 读取。
- 邮件组件 63 例通过，含 SMTP 协议。缺少域名的收件地址在构造邮件时即被拒绝。

两套锁文件合计更新了 37 个直接依赖的解析版本，各只保留一份 Vite 8.3.8。Oxc 的 WASM runtime 仍定向指定为 1.2.5。依赖升级后、登录趋势修复前，两套全功能前端均通过严格安装、生产审计、lint、生产构建和下表所列的完整浏览器测试。生产依赖审计均为零，开发工具链仍有公告，见[前端依赖维护](../template/quality-assurance.md#前端依赖维护)。

| 全功能前端 | 测试文件 | 细指针用例 | 触屏用例 | 浏览器用例合计 | Node 配置用例 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 默认 | 221 | 2,150 | 426 | 2,576 | 19 |
| 本地化 | 227 | 2,214 | 438 | 2,652 | 19 |

Spartan 1.11.3 的定制登记检查覆盖 43 个组件，15 个定制均保留，helm 源码未变。升级前后的 healthcheck 都正常退出。升级消除了依赖版本提示，仍报告三项原有迁移建议（Helm input id、Brain Toggle Group、Brain Select），本轮未执行自动迁移。

工作台用同一组七天数据、同一 1440 × 960 视口做有头对比。TanStack Charts 1.5.0 与 1.6.1 的 SVG 路径、坐标轴和配色一致。两版的登录趋势图默认只把最近的一个点传给提示框，另一条线的值被误报为 0。改用 `focus: 'group-x'` 后，提示框同时收到同一时段的成功登录数和失败告警数。默认焦点环只跟随主点，现用 `whenFocused` 分别标出两条线在该时段的值。

修复后在同一视口悬停到 12 月 26 日，提示显示成功登录 49 次、失败告警 5 条，两条线各有一个焦点标记。默认版与本地化版的工作台测试各 33 例全部通过，lint 和生产构建均通过。

30 个场景通过生成与文档检查，含前端的 25 个场景均通过 Prettier。完整构建、测试和运行时矩阵由[本轮 PR 的 CI](https://github.com/zengqinglei/leistd-net/actions?query=branch%3Azengqinglei%2Fdependency-upgrades-20261229+event%3Apull_request) 执行。
