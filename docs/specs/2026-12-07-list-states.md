# 列表三态共享组件与非表格列表等高

- 状态：已完成
- 风险档：中（新增共享组件，11 张表格与 5 处非表格列表迁移，规范改写）
- 来源：下游运行监控反馈第 6 条（`2026-12-06-ops-monitoring-feedback.md` 的后续），用户 2026-12-07 选定「共享组件 + 等高」，有数据时表格高度维持按内容收缩

## 1. 需求

模板现状（2026-12-07 核对）：

- 11 张表格都有骨架、Empty 与失败重试，三态等高（#376），但「筛选无匹配」没有清除筛选入口；每张表在跨列格里各写约 40 行相同结构的 Empty 标记。
- 非表格列表骨架与空态、失败不等高：空态各写 `py-6`/`py-8`/`py-10`。本次范围 5 处：平台仪表盘最近操作、工作台通知、顶栏通知面板、单用户分配角色与批量分配角色的角色列表（都有骨架、空态、失败三个分支）。登录设备与工作台设备卡延后：至少有当前会话，成功返回空数组的分支实际到不了。

### 1.1 验收

- Given 表格或非表格列表，When 进入暂无数据、筛选无匹配、首次加载失败，Then 都由共享组件渲染 Spartan Empty：暂无给领域图标、标题、说明，可投影额外动作（如租户人员的「授予」）；筛选无匹配给通用文案与「清除筛选」按钮，点击清空该列表的全部筛选与搜索并恢复结果；失败给失败提示（有原因时一并显示）与「重试」，保留 `role="alert"`。
- Given 页面没有筛选，Then 不出现筛选无匹配态（不传 `filtered`）。
- Given 本次范围内的非表格列表，When 骨架、空态、失败切换，Then 容器高度不变（Chromium spec 用 `getBoundingClientRect()` 比较三态）；表格高度测试夹具接真实共享组件并加筛选无匹配态。
- Given 列表已有数据后刷新失败，Then 保留内容与原有提示（如通知面板的历史加载失败提示），不切到失败态。
- Given 有数据的表格，Then 高度仍按行数收缩（不加表框最低高度）。
- 11 张表格与上述 5 处非表格列表不再手写 Empty 结构；`frontend-lists.md` 写明用法与非表格列表等高约定。

## 2. 方案

- 新增 `shared/components/list-empty`（`app-list-empty`），宿主即 Spartan Empty（`p-6`，居中填满父容器高度）。输入：`icon`、`title`、`description`（暂无态）、`filtered`（布尔）、`failed`（布尔）、`error`（可选失败原因，非空也视为失败）；输出：`retry`、`clearFilters`；默认内容投影进暂无态的 `hlmEmptyContent`，放领域动作。优先级：失败 > 筛选无匹配 > 暂无。只有布尔失败标志的调用方（最近操作、通知）传 `failed`；首次失败与有数据刷新失败的分支仍由调用方判断。筛选无匹配与失败用通用词条（`common.noResults`、`common.noResultsHint`、`common.loadFailed`、`common.clearFilter`、`common.retry`），新增 `common.noResultsHint`（根 `en.json`、`zh-CN.json` 与关闭本地化时组件内的英文文本两种形态），删除各表重复的 `emptyFiltered*` 词条、表组件内联英文与相应断言；暂无态说明只留与暂无数据有关的提示。分布式事件的 `noResults` 仍用于分面选项。
- 表格：跨列格保持 `h-(--table-placeholder-height)`，内放 `<app-list-empty>`；表格组件加 `clearFilters` 输出，由列表所属页面或面板实现，工具栏不新增按钮：
  - URL 驱动的服务端列表（用户、角色、租户、操作记录、开放应用、Webhook 订阅与投递）：一次合并导航清除本列表的筛选与搜索、回第一页，保留页签、排序与每页条数，由既有订阅发起请求；搜索框即时值与待防抖写回一并清空。Webhook 统计区间不属于列表筛选。
  - 本地筛选：机器客户端清空 `kind` 与搜索并回写 URL；租户人员清空本地 `search`。
  - 分布式事件：复用工具栏已有的 `setView(view())`，把当前页签的有效筛选判定传入表格，工具栏与空态用同一判定。
  - 服务 API 没有筛选，不绑定 `filtered` 与 `clearFilters`。
  - 列表失败重试沿用各表现有输出；Webhook 投递表接 `reload`（其 `retry` 是重发单条投递）。
- 非表格列表：骨架、空态、失败放在同一个容器里，容器高度取能容纳该处骨架、暂无与失败（含内边距与按钮）的共同高度，写成该容器的定高；Empty 用 grid/flex 填满并居中，较长说明可换行。不够时加骨架行数而不是压缩 Empty。最近操作的 `<ul>` 下仍用 `<li>` 承载空态。
- 规范：`frontend-lists.md` 第 23 行改为引用 `app-list-empty`，写明表格只在跨列占位格用 `--table-placeholder-height`、非表格占位共用高度、清除动作由列表所属页面或面板处理；`frontend-ui.md` §2.6 第 86 行保留通用页面级 Empty 约定，列表场景指向组件，衔接 §1 的首次加载、刷新保留内容与重试。

## 3. 计划

1. 组件、词条与组件 spec（三态渲染、优先级、两个输出、无筛选时不出现清除）。
2. 11 张表格与页面的清空筛选方法；页面 spec 各取一个服务端（用户）与本地（机器客户端）代表，断言清除后结果恢复。
3. 5 处非表格列表等高与 spec。
4. 三个工作区 lint / tsc / prettier / 相关 spec，full 档形态交 CI；有头核对一张表格与平台仪表盘。

## 4. 结果

- 新增 `app-list-empty`（`ListEmpty`）与 `common.noResultsHint`；11 张表格改用组件，其中 9 个表格组件向上加 `clearFilters` 输出（租户人员在抽屉内直接清空本地搜索，服务 API 无筛选；分布式事件表另加 `filtered` 输入，工具栏「清除筛选」与空态共用 `hasActiveFilters()`）；Webhook 投递表列表重试接 `reload`；服务 API 不绑定筛选。
- 5 处非表格列表定高：平台最近操作 `h-56`、工作台通知 `h-64`、通知面板 `h-66`、两个角色弹窗 `h-60`，Chromium spec 实测骨架、暂无、失败等高；通知面板已有数据时历史失败保留条目与提示。
- 偏差：无人引用的 `tenants.staff.noMatch`、`layout.notifications.loadFailed`、`distributedEvents.retry`、`distributedEvents.loadFailed` 一并删除（通知面板首次失败改用通用「列表加载失败」）；新增 `distributedEvents.emptyTitle`、`users.rolesDialog.emptyTitle`；重试与清除的测试标识统一为 `list-retry`、`list-clear-filters`；租户人员在「有人员但搜索无匹配」时显示筛选无匹配，沿用原判定。为守读取成本上限，两篇规范压缩了几处无关措辞，两处跨篇链接改为文字引用。
- 验证：三个工作区 prettier / lint / 类型检查 / shared、features、layout spec 通过（120 / 112 / 134 个文件）；静态闸门 52 道通过；有头（Mock）Webhook 订阅搜索无匹配显示「无匹配结果」与「清除筛选」，表体 285px 与骨架同高，点击后 URL 只剩 `page=1`、恢复 20 行；平台仪表盘最近操作在 Mock 下有数据，等高以 Chromium spec 实测为证据。
