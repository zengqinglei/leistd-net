# 前端列表、表格与详情规范

通用样式与交互见[前端界面规范](./frontend-ui.md)。

## 1. 状态与数据

- 分页、排序、筛选只取 `queryParamMap`（经 `listRequests` 去重），用 `router.navigate({ queryParams })` 回写，非法值回退默认，不存 localStorage。
- 详情页 id 只取路由参数，分段／标签选中项放 query；切 id 重载并丢弃迟到响应，状态留组件。
- 服务端分页与排序见 [API §5](./api.md#5-分页规范)。

## 2. 数据表格

- 滚动列 `flex-1 overflow-y-auto` 加 `*:shrink-0`。
- 用 TanStack Table（服务端 `manualPagination`/`manualSorting`/`rowCount`）、`app-table-paginator`、`app-faceted-filter`。
- 列按优先级 `primary`/`secondary`/`tertiary` 裁剪，`tableViewportSignal()` 给上限；外框挂 `[appTableFit]="tableViewport()"`，放不下再降档，手写表用 `fit.shows(priority)`。不加「列设置」。
- 列用 `columnType(<类型>)` 生成宽度与 `meta`，`th`/`td` 挂 `[appColumn]`，不手写宽度、对齐与 `max-w-*`，选型见 `COLUMN_PRESETS`：同类数值组用 `figure`，居中用 `metric`；表头放不下折行。操作列传 `slots`，定宽列含展开箭头传 `expander: true`；最窄档必显定宽列合计 ≤200px。截断由 `td[appColumn]` 提示全文。验收 390/1067/1280/1440/1920。
- 数据列标 `detail: true`；TanStack 按 `getRowId` 的实体 id 管展开，不另建状态，箭头在首个数据列，无可展开的行留同宽占位；按定义顺序补 `hiddenDetailColumns(table)`，复用 `columnLabelKeys` 和 `ng-template[appColumnValue]`（`cell`/`detail`），显示全文和完整时刻；末尾补未列字段。
- 有界标量、枚举、短文本随行返回；无上界的（快照、日志、嵌套集合）只返摘要，展开或开抽屉时按 id 查。子数据按需分页，按行记状态、丢弃迟到响应。
- 抽屉经 query 写实体 id 还原；摘要列齐表格各列。
- 可排序表头用 `hlmBtn variant="ghost" size="sm"`，与列对齐；`[attr.aria-sort]` 用 `tableSortAria`。
- 骨架用 `app-table-loading`，传实际行高；`@defer` 配 `@error`，放 `app-table-load-error`。暂无、筛选无匹配、失败用 `app-list-empty`，暂无态可投影动作；表格放跨列格（仅此用 `h-(--table-placeholder-height)`），非表格三态同容器定高，不够加骨架行。时间列用 `appDate` 的 `short`，`full` 放可聚焦 Tooltip；审计表按秒对时用 `full`。
- 行操作用 `app-row-actions`（自带收菜单与禁用原因），常用在前；破坏性项（删除、停用、重置凭据、移除访问）标 `destructive`。
- 一个动作只放一处：看这一行或弹窗能决定的放行上；看完材料才能决定的放抽屉，针对其子记录的留在该条旁。预览、跳转、复制、下载不算动作。状态不适用或无权限的不显示，暂时做不了的置灰写原因，条件同后端；都无动作就不留该列。
- 只读溢出用 `readonly-list-popover`，摘要全可点、数量完整；仅此处截断可免全文入口。
- 手写控件的禁用原因不进数据格，以 `aria-describedby` 关联；自身弹 Tooltip 的（会改写它）并进可访问名称，置灰时 Tooltip 挂外层。
- 单元格默认一行、最多两行（主值加一条 `text-xs`），徽章不折行；放不下依次并进次行、单独成列、徽章留最要紧一枚、移进展开行；长文 `line-clamp-2`，矩阵、对照表不限。
- 主列为名称加次要标识，名称至少约 90px：首字母头像先隐藏（见用户表 `@container/identity`），同排只放「你」，其余写次行。真实图片或混排几类对象才放图标（`size-8 gap-3`，传 `leading: true` 计入下限）。
- 同一信息一行只出现一次，开关旁不放同义徽章；两个状态各占一列、列名写明归属。

## 3. 后台列表页

- [页面标题](./frontend-navigation.md#2-布局与页面标题) → 指标卡 → 页签 → 工具栏 → 表格 → 分页。
- 页签只切换不同面板，不当筛选；用 `app-page-tabs`，弹窗用 `appTabsScroll`。计数只标待关注异常，单独取，全组同显同隐，首屏未到放小转圈，刷新留旧值；列表总数随列表返回。
- `app-stat-panel` 用 `grid-cols-2 @[54rem]:grid-cols-4`（三卡三列）；可下钻用按钮带筛选跳转。
- 异常数仅正数用 `text-destructive`；对比缺失显示「无可比数据」。
- `appToolbarFit` 左组（`data-toolbar-left`）搜索、分面回显；右组时间范围（记录列表，切 Tab 清除）→ 重置 → 刷新 → 次要操作，都用 `secondary`；主操作在页面标题。`app-list-filter-reset` 默认条件禁用，与空态共用，回第一页，留排序与页大小。
- 时间范围（`#dateRange`）传 `rangeFormat`、`rangePlaceholder` 按语言实测定宽；超宽时与重置进筛选 Sheet，无时间范围时重置只收图标；`data-toolbar-action` 用 `icon`。
- 主状态（含操作结果）用 `app-status-segment-filter`：行内含「全部」≤5 项，切换只改本组，选项收窄保留选中项，仅需关注项标件数。很少单看的标 `more` 收进「更多」，两态不收。默认「全部」居首；平时只用有效项的（账号、启停类配置）默认有效项，用 `allLast`、`searchAllLabel`，地址「全部」写 `all`，件数跳转带上。其他用分面，选项文案收短。
- 有勾选或筛到可批量状态才显示选择条；不可操作行保留禁用复选框，原因按 §2。
- 确认框写明对象；批量写条数、范围、后果与重复执行影响。
- 主列名称是链接，点它开只读详情，整行不可点；链到别页时操作列留「查看详情」，没有详情用行首展开。记录类表格首列写内容，时间放数据列最右。

## 4. 详情抽屉

- 详情只写文字，底栏只放「关闭」、查看类按钮与 §2 留在抽屉的动作；小配置不另做，名称用普通文字，未列内容放行首展开。表单里建后不可改的字段用 `app-readonly-field`，不用禁用控件；底栏只放取消、提交、预览、测试，保存即发布写「发布」。
- `hlmSheetTitle` 后紧接状态徽章，下行 `text-xs` 元信息和 `app-copyable-id`；标题行不放动作（处理队列「下一条」除外）。
- 正文依次为 `hlmAlert`（失败原因与下一步）、摘要 `dl.field-panel`（空则不渲染）、分区（影响判断的在前，条目多的收起并在标题写数量，批量操作在所操作列表上方）：不用 Tabs，标题 `text-sm font-semibold` 在块外，组内 `gap-3`、组间 `gap-8`；一块只一层框。
- `dl` 用 `grid-cols-[8rem_minmax(0,1fr)]`，长标识 `break-all`，空值写「-」；带按钮时加 `items-center`，`dd` 用 `flex items-center gap-1`，按钮 `shrink-0`。
- 原始长文本用 `pre`（`bg-muted rounded-md font-mono text-xs`）；滚动块限 `max-h-*`。
