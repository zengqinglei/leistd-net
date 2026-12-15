# 表格列宽、对齐与截断全文（下游列宽复盘吸收）

状态：已完成 · 风险档：高（共享表格层契约变更：去掉 `weight`、`appTableFitContent`、`TITLE_CONTENT_CLASS`，11 个表格迁移） · 关联：[本主题 PR](https://github.com/zengqinglei/leistd-net/pulls?q=is%3Apr+head%3Azengqinglei%2Ftable-column-widths-20261215)

来源：下游业务线 2026-12-15 员工端表格列宽与对齐复盘（四个业务仓已统一，提供参考实现与规范）。反馈 7 项，业务仓特有阈值（单表定宽常量、审核队列表内横向滚动）明确不带入。

## 1. 需求

### 1.1 现状（模板 `4b5c6b83`）

| 反馈 | 模板现状 |
| --- | --- |
| 1 列类型预设 | 缺。列元数据只有 `priority`/`locked`/`detail`/`weight`；列宽、对齐由各表 `headClass`/`cellClass` 手写（`ACTIONS_COLUMN_META` 为 `w-px text-right`）。TanStack `columnSizingFeature` 未注册，列定义写 `size`/`minSize` 不起作用。 |
| 2 余量分配 | `TableFit` 在原生自动表格布局下量最小内容宽，再按 `weight` 分余宽（2026-12-11 加入）；短字段随宽屏按权重放大，列宽随内容与语言变。 |
| 3 收列 | TanStack 表已统一 `columnVisibility`；判据是 `scrollWidth`（依赖内容），因此需要 `appTableFitContent` 与语言观察器触发重算。模板没有手写表格。 |
| 4 操作列 | `w-px` 随内容收缩；首屏骨架与空表时宽度不同。 |
| 5 展开箭头列 | 操作记录表把箭头放在时间列，表不挂 `appTableFit`；其余表箭头在主列。 |
| 6 截断全文 | 只有操作记录的操作内容与排序表头接了 `appTruncatedTooltip`；其余列无全文入口（目前不截断，宽屏下靠撑宽）。 |
| 7 规范 | `frontend-lists.md` §2 只写了 `weight`，无宽度、对齐与多宽度验收。 |

### 1.2 决策

逐项按设计原则 §5（终局、优先官方机制、不过度设计）取舍，全部采纳；第 1、3、4 项的做法与参考实现不同，理由随回执回给下游。

| # | 决定 | 做法 |
| --- | --- | --- |
| 1 | 采纳，改进 | 注册 TanStack 官方 `columnSizingFeature`，`size`/`minSize` 成为正式列定义属性，`column.getSize()` 取值（参考实现未注册，属性只被自家代码读取）。`columnType(<类型>, meta?)` 产出 `size`/`minSize`/`meta`（含 `type`、`align`、`numeric`）；主列、控件、操作列也走 `columnType('title' \| 'control' \| 'actions')`，替代 `TITLE_COLUMN_META`/`ACTIONS_COLUMN_META`，入口只有一个。手写表用 `th[appColumn]="<类型>"`/`td[appColumn]`，与 TanStack 列同一指令。 |
| 2 | 采纳 | 有 `th[data-column-type]` 的表 `table-layout: fixed`。各类型的声明宽度是下限，「放得下」按下限之和判断；放得下时 `TableFit` 把余量按类型权重（主列/摘要/折行 3、短文本/编号 2、日期/状态/指标 1；数字列、勾选与操作列 0，不放大）分给各列，`title`/`summary` 到 480px 封顶后让给其他列。最窄档放不下时定宽列保持下限，弹性列按下限比例压缩。（用户评审后由「短字段定宽、余量只给主列」改为此做法：参照浏览器自动布局、Ant Design、MUI DataGrid 的按权重分配，避免宽屏下只有首列被拉长。）不需要显式标记属性：样式按 `th[data-column-type]` 生效，未挂 `TableFit` 的子表弹性列由浏览器均分余量。宽度按 16px 根字号的 px 声明，渲染成 rem，随浏览器默认字号缩放。 |
| 3 | 采纳，改进 | 收列只用 `columnVisibility`（手写表 `fit.shows(priority)`）。「放得下」= 可见固定列的渲染宽度 + 弹性列 `minSize` 之和 ≤ 容器宽，与内容、语言无关，因此删去 `appTableFitContent`、语言观察器与 `weight`。可见列集合由外部改变（如勾选列随批量操作出现）时从视口上限重新判断。最窄档不设表格下限，弹性列分剩余宽度。 |
| 4 | 采纳，改法不同 | `columnType('actions', { slots })` 声明 ≥`sm` 平铺的最多按钮数（含「…」），列宽按槽数定，`<sm` 固定一槽（与全部收进菜单的规则同一断点）。不按 DOM 数按钮：无行时数不到按钮，宽度仍会在数据返回时跳。 |
| 5 | 采纳 | `columnType(<固定类型>, { expander: true })` 在 `size`/`minSize` 上加展开控件宽度（2rem），并强制 `primary` + `locked`；手写表 `th[appColumn][appColumnExpander]`。弹性列下限已容得下箭头，不加宽。操作记录表改挂 `appTableFit`。 |
| 6 | 采纳 | `td[appColumn]` 组件包一层截断元素：截断时挂 Spartan Tooltip 并给 `tabindex="0"`，放得下无提示、无 Tab 停靠点；焦点环画在内侧（单元格 `overflow: hidden` 会裁掉外侧环）。单元格内自行截断的文字（`truncate`、`line-clamp-*`）自动一并测量，自带全文提示（`appTruncatedTooltip`）的元素跳过（下游复盘：手动标记容易漏）。`actions`/`control`/`wrap` 不包、不挂观察器。`appTruncatedTooltip` 接受多个测量元素并量纵向溢出。 |
| 7 | 采纳 | `frontend-lists.md` 补「列宽与对齐」：类型选择与对齐规则、最窄档必显列约束、390/1280/1440/1920 验收；参考宽度表只在 `COLUMN_PRESETS` 的注释里维护（单一信息源），规范链接过去。读取成本闸门余量 36 字符，新增内容在同篇删重抵消。 |

不带入：单表定宽常量、审核队列表内横向滚动（下游已声明）、参考实现的 `data-proportional-columns`/`data-keep-primary-widths` 标记属性。

### 1.3 验收

- Given 宽屏 1920 的用户、角色、租户表，When 渲染，Then 各列不低于预设下限，余量按类型权重分给各列，主列不超过 480px；从 1280 到 1920 各列同步变宽。（`table-fit.spec`、`growColumns` 单测；人工截图）
- Given 弹性列下限不同且余量不够平分，Then 下限高的列取下限，其余平分，总和等于可用宽度。（`splitSpareWidth` 单测）
- Given 容器宽度小于当前档位各列下限之和，Then 降一档收列；拉宽后回到放得下的最宽档；不超过视口上限；表格晚于容器出现也能判断；可见列集合由外部改变时重新判断；内容与语言变化不改变档位。（`table-fit.spec`）
- Given 操作列声明 3 槽，When 首屏骨架、空表、有数据，Then 列宽相同；`<sm` 时为一槽。（`table-column.spec`；人工）
- Given 列定义 `columnType('datetime', { expander: true })`，Then `size` 加 2rem、`priority` 为 `primary` 且 `locked`。（`table-column-meta.spec`）
- Given 单元格文字被截断，When 悬停或键盘聚焦，Then Tooltip 显示全文；放得下时无提示、无 `tabindex`；`actions`/`control`/`wrap` 单元格不包截断元素。（`table-column.spec`）
- 金额、比率、计数列表头与数据右对齐并用等宽数字，`metric` 居中；排序按钮在右对齐列贴右缘。（`table-column.spec`；人工）
- 在 390、1280、1440、1920 下检查中英文：列显隐、操作可达、无页面横向溢出、截断有全文入口。（人工，有头浏览器截图）

## 2. 方案

### 2.1 共享层

- `table-features.ts`：features 增加 `columnSizingFeature`；`AppColumnMeta` 去掉 `weight`，增加 `type`、`align`、`numeric`、`expander`、`slots`。
- `table-column-meta.ts`：`COLUMN_PRESETS`（类型 → `size?`/`minSize`/`align`/`numeric`，注释列出参考宽度）、`columnType()`、`isColumnShown()`（`tableColumnVisibility` 与 `fit.shows` 共用）；删 `TITLE_COLUMN_META`、`ACTIONS_COLUMN_META`、`TITLE_CONTENT_CLASS`。操作列的吸附、背景与分隔线 class 由 `columnType('actions')` 带出。
- `directives/table-column.ts`（新）：`th[appColumn]` 指令与 `td[appColumn]` 组件，输入 TanStack `Column` 或类型字符串，渲染 `data-column-type`、`data-align`、`data-numeric`、`data-column-min`（弹性列下限 px）、`--column-size`（固定列 rem）、`--column-slots`（操作列）。
- `directives/table-fit.ts`：按 §1.2 第 3 项重写判据；弹性列宽写 `--column-flex-width`（占布局宽的百分比），表格下限写 `--table-min-width`；暴露 `shows(priority)`。
- `styles.css`：`table-layout: fixed`、列宽变量、截断（除 `actions`/`control`/`wrap`）、`wrap` 折行、对齐、等宽数字、右对齐与居中列的排序按钮外边距、操作列槽宽（`<sm` 一槽）。

### 2.2 页面

11 个表格（含分布式事件 4 个视图与租户员工抽屉）全部改用 `columnType`、`[appColumn]`，删去 `data-weight`、`appTableFitContent`、主列移动档 `w-full`/`contain` 写法。最窄档必显列的固定宽度之和控制在约 200px 内（390 视口下主列至少留约 150px），超出的列降为 `secondary` 进展开详情。

### 2.3 兼容与回滚

模板前端共享层契约变更，生成项目按下游同步说明迁移（回执列出替换对照）。回滚即还原本 PR。

## 3. 计划

1. 共享层 + 单测（`table-column-meta.spec`、`table-fit.spec` 重写、`table-column.spec` 新增、`truncated-tooltip.spec` 补多元素）。
2. 11 个表格迁移，更新受影响的表格 spec。
3. `frontend-lists.md` 与 `COLUMN_PRESETS` 注释；`measure-template-read-cost.py --check` 通过。
4. 验证：`identity-all-features` 工作区 `-Sync` 后跑共享层与表格 spec、lint、构建；条件分支（`TenantWorkspace`、`LocalIdentity`、`IncludeLocalization`、`IncludeWebhooks`、`IncludeDistributedEvents`、`IncludeOperationRecords`）由 PR CI 覆盖；有头浏览器在 390/1280/1440/1920 截图，出现状/方案对比页。
5. 送 Codex 代码审查，开 PR，CI 绿且审查通过后合入；回执发下游。

不做：统计表样例页（模板无统计表；`metric` 预设随类型表提供）。

## 4. 结果

- 共享层按 §2 落地，11 个表格迁移完毕。实施中另做三处调整：
  - 状态徽章在 `td[appColumn]` 内自动截断；用户表的状态列允许多枚徽章换行。
  - 用户邮箱与角色、应用回调地址改为定宽 `text` 列，避免 1440 宽度下过早收列。
  - `columnType` 不接收 `align`/`numeric`，对齐只由类型决定。
- 用户评审后改为按权重分配余量、主列 480px 封顶（见 §1.2 第 2 项）；数字列不放大，右对齐列后接左对齐列时后一列左侧多留 32px，避免两列内容贴在一起；状态列多枚徽章在 1440 下换行，按评审保留（提高下限会让 1440 少一列）；判断档位改用量到的可用宽度，修掉 CI 上偶发的「变宽后不回到宽档」。
- 吸收下游现状复盘两项：
  - 各档都保住列下限，最窄档仍放不下时表格在容器内横向滚动，不再把主列压到几十像素；不加 compact 档，因为最窄档本来只显示 `primary` 列。
  - `td[appColumn]` 自动测量单元格内带 `truncate` 或 `line-clamp-*` 的文字，跳过自带全文提示（`appTruncatedTooltip`）的元素，删除 `data-cell-text`。
  - 为保证 390 宽度下不滚动，`title` 下限从 180 降到 144。
- 测量前先撤掉上一轮的弹性列宽，否则浏览器会把差额摊给定宽列，导致误判收列。
- 验证情况：
  - `identity-all-features` 场景下，shared 与 platform 的 69 个文件、709 个用例通过，eslint 与两份 tsc 通过，读取成本闸门通过。
  - Mock 有头截图覆盖五个列表页 1920/1440/1280/390，与 develop 演示站对比，1440 下各表无横向滚动、全列可见。
  - Webhook 与分布式事件表未在本地场景跑，交给 PR CI 矩阵。
- 审查：Codex 额度耗尽，改由独立审查代理审查，结论"通过"，非阻断项已修。

