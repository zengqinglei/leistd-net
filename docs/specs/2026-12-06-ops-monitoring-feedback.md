# 下游反馈：作业运行历史、逐租户读宿主设置、流转时间线、表格占位等高

状态：已完成 · 风险档：中 · 关联：—

## 1. 需求

来源：下游运行监控与时间线优化一轮的反馈（4 条，沿用下游编号）。取舍依据 `docs/architecture/design-principles.md#5-变更取舍原则`；第 1、3 条的取舍由用户 2026-12-06 确认。

### 1.1 逐条结论

| # | 反馈 | 结论 | 落位层 |
| --- | --- | --- | --- |
| 1 | 作业执行历史失败行多出异常行与租户 ID 行；运行记录存异常消息；失败租户显示名称 | 不采纳（项目级），回执给修法 | 项目级 |
| 2 | 逐租户作业在租户作用域读宿主级设置抛 `HostScopeUnavailableException` | 采纳文档部分；不加 API 或钩子 | 框架文档 |
| 3 | 模板收录基于 Spartan Trace 的流转时间线组件与规范 | 暂不采纳 | — |
| 4 | 空态与失败占位与骨架等高，由 `app-table-loading` 统一提供 | 采纳 | 模板 |
| 5 | 状态徽章收敛为三档（中性、warning、destructive），不再用 success；`app-status-badge` 加 `tone`，各领域一张 status→tone 表 | 采纳，单独 PR | 模板 |

**第 1 条**：模板没有作业监控页与运行记录，运行记录的形状按 `docs/specs/2026-10-23-recurring-job-run-observer.md` 归宿主（框架只交 `IRecurringJobRunObserver`，结果里带完整 `Exception`）。显示问题现行规范已覆盖：`template/docs/standards/frontend-ui.md` §2.3「状态列完整单行，原因传 `app-status-badge` 的 `reason`」、`frontend-lists.md`「原因不进数据格」。存异常消息与现行原则相反（`docs/architecture/operation-records-principles.md` 不落原始异常消息；分布式事件只存类型名），不作为框架规则；下游真实问题是逐租户失败被汇总成 `InvalidOperationException`、盖住了原始类型，回执建议汇总时记下首个失败的原始类型，确需消息时参照操作记录 `FailureDetail`（仅宿主可读、限长、调用方确认可公开）。遍历租户时已有可用名称的随运行记录保存，名称缺失时显示 ID，不需要框架批量查名接口。

**第 2 条**：租户上下文读进程级设置抛异常是有意设计（`framework/docs/components/settings.md` 回落顺序一节；`SettingResolutionTests` 中不返回代码默认值的理由），自动回落会推翻它；反馈中的逐租户辅助方法是下游自己的封装；框架的 `ITenantDatabaseRunner.ForEachDatabaseAsync` 按物理库执行、已有多个调用方，本轮只有一个需要在循环外读进程级设置的场景，调用方提前读取并捕获该值即可，加钩子不满足扩展点原则。`SettingScopes.Host` 已声明作用域，单项读取在租户上下文抛异常、批量读取跳过，只补文档符合这项契约。缺口在文档：`settings.md` 只写了租户请求里怎么读，后台作业与逐租户循环没写。

**第 3 条**：模板没有状态流转或审核历史可用它，收进来只靠单测维持、生成项目里是死代码；模板出现流转类功能时再评估。

**第 4 条**：骨架 5 行，行高普通指针宽屏取 `rowHeight`、窄屏取 `compactRowHeight ?? rowHeight`，粗指针再取 61px 下限（`styles.css`）；空态与失败单元格固定 `min-h-64`（256px），与骨架高度无关：如角色表普通指针 5×53=265px，粗指针 305px，加载完变空态时表体都会变高或变矮。租户员工面板的筛选无匹配没有最小高度；分布式事件页首次失败与无结果时卸载表格、改出页级 Empty，表头和列表区域整体消失。`frontend-ui.md` 要求骨架占住内容最终位置与大致尺寸、状态切换不跳。

**第 5 条**：下游盘点与裁决见反馈附件；用户 2026-12-06 确认模板同步、单独一个 PR，先出改前/改后对比页确认。口径与下游一致：中性覆盖正常、进行中与正向终态，warning 只表示需要人处理（含可重试的失败），destructive 只用于终局异常；`success` 退出状态徽章，分类与计数徽章不变。方案与验收见 `2026-12-06-status-badge-tone.md`。

### 1.2 验收

- Given 生产同构的 `hlmTable`/`hlmTBody` 与跨列占位，When 同一表体经历骨架、空态、首次失败，Then `tbody` 高度一致（内容放得下时；更高的文案自然撑开）。`table-loading` 组件单测按两组行高输入断言：常规 49px → 245px、窄屏 57px → 285px，粗指针（`setCoarsePointer`）→ 305px；旧 `min-h-64`、变量未继承、漏用粗指针下限都会让它失败。
- 分布式事件页首次失败与无结果时表格保持挂载，占位在表体内、重试可用（页面单测改旧断言；有头核对该页加载 → 空态）。
- 模板里所有表格的空态与失败占位改用统一写法（`git grep` 核对，含租户员工面板）。
- `framework/docs/components/background-jobs.md`「使用」一节给出逐租户读进程级设置的示例，`multi-tenancy.md` 逐库用法、`settings.md` 进程级段落、`ITenantDatabaseRunner` 的 `<remarks>` 指向它（人工核对）。

### 1.3 方案

- **占位等高**：`app-table-loading` 宿主接收两档行高输入与骨架行数，按现有宽度与指针规则派生一个实际行高变量（含粗指针 61px 下限），骨架 `tr` 用它，占位高度变量 = 行数 × 实际行高；`styles.css` 不再单独计算骨架行高下限。列表的空态与失败统一放在 `td[hlmTd][colspan]` 上，用 `h-(--table-placeholder-height)`（表格布局下内容更高时撑开），`hlmTd` 的 `align-middle` 居中，内部仍是 Spartan Empty（同 Spartan Data Table 示例在跨列单元格上设 `height`）。分布式事件页改为保持表格挂载，把空态、首次失败与重试交给共享表格的 `tbody > tr > td[colspan]`，行高沿用共享表格（目录 85px、其余 53px）；租户员工面板三种状态共用的跨列单元格一处设置。`frontend-lists.md` 记录写法。
- **文档**：`background-jobs.md`「使用」加逐租户读进程级设置的示例：经 `AddHostSettings` 绑定（含构建后的 `UseHostSettings()` 接线）后读 `IOptionsMonitor<T>`；或在进入循环、打开租户工作单元之前，于显式宿主上下文经 `ISettingProvider` 读一次，把值交给回调——切换 `ICurrentTenant` 不改变已绑定工作单元的连接归属。「注意事项」逐库入口、`settings.md` 进程级段落、`multi-tenancy.md` 逐库用法与 `ITenantDatabaseRunner` 的 `<remarks>` 指过去。

## 4. 结果

第 2、4 条由 PR #376 交付，第 5 条由单独 PR 交付（见 `2026-12-06-status-badge-tone.md`）；回执已交下游。

- 第 4 条：`app-table-loading` 宿主派生实际行高与 `--table-placeholder-height`（含粗指针下限，`styles.css` 不再另算）；10 个列表表格与租户员工面板的跨列格用该高度，表格里的 Empty 用 `p-6`（单元格已定高，原 `p-12` 让 49px 行高的失败态超出 5 行约 18px）；分布式事件页保持表格挂载，空态、首次失败与重试进共享表体，空态时隐藏分页器（沿用原先空态无分页器的外观）。`frontend-lists.md` 一句写法。
- 第 2 条：组件文档代码示例只能用本家族类型（`docs/framework/development-guide.md` §5.1，漂移闸门强制），这一读法跨设置、多租户、后台作业三个家族，故 `background-jobs.md` 新增一节用文字给出两种读法与边界，不放代码块；`settings.md`、`multi-tenancy.md`、`ITenantDatabaseRunner` 的 `<remarks>` 与「注意事项」逐库入口指向它。
- 验证：`identity-all-features`、`identity`、`identity-workspace` 三个工作区 prettier、lint、类型检查与相关 spec 全部通过（36/36/49 个文件）；`table-loading` 宽屏 49px、窄屏 57px、粗指针三组 `tbody` 高度在骨架、空态、失败下相等，去掉单元格高度、去掉宿主变量、去掉粗指针下限分别失败；静态闸门 52 道通过。有头（Mock，请求延迟 1.5s）：分布式事件页发件箱骨架 → 空态 265px 不变，事件目录 425px 不变。
