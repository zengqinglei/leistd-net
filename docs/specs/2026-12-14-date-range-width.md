# 日期区间控件按语言实测定宽

状态：已完成 · 风险档：中 · 关联：本分支 PR

来源：用户 2026-12-14 试用反馈「日期控件太长、留白太多」。用户裁决：占位文字改为「开始日期 ~ 结束日期」，日历按钮保留，按当前语言实测宽度。

## 1. 需求

现状（develop `f65a7c92`）：操作记录、Webhook 投递、分布式事件三处工具栏日期区间写死 `w-[20rem] md:w-[18rem]`（按英文最长写法估算），中文选中值约 170px、占位「时间范围」约 56px，控件 288px，空态留白明显；每增一种语言要手工重量。

### 1.1 验收

- Given 任一支持的语言，When 工具栏展开，Then 日期区间控件宽度 = max（当年 12 个月样本区间，占位文字）在输入框字号下的实测宽 + 外框（边框、内边距、清空与日历按钮，触屏按钮 44px）+ 少许余量，限制在 12–24rem；占位文字与最长选中值都不截断。
- Given 切换语言、字体加载完成或跨过 md 字号断点，When 重新渲染，Then 宽度随之重算，无需刷新。
- Given 工具栏收起，Then 控件进入底部面板铺满，行为不变；收起判断使用同一宽度。
- 占位文字改为 `common.dateRangePlaceholder`：「开始日期 ~ 结束日期」/「Start date ~ End date」；读屏标签与日历按钮名称不变。

不做：其他控件（搜索框可伸缩、筛选按钮随内容、设置页字段统一宽度对齐，均符合惯例）；超上限时的悬停全文（短格式日期实际达不到上限）。

## 2. 方案

- `date-range-query.ts` 加 `dateRangeSamples(format)`：当年每月 28 日格式化成区间。
- `app-list-filter-reset` 加 `rangeFormat`、`rangePlaceholder` 输入，把样本与占位文字渲染进隐藏标记 `[data-toolbar-range]`。
- `ToolbarFit` 把标记里的文字复制进量尺中的一个 grid（与输入框同为 `text-base md:text-sm`，内边距折算外框，`min-w-48 max-w-96`），实测宽写入宿主 `--toolbar-range-width`；内联控件用 `w-(--toolbar-range-width)`，量尺本身计入收起判断。重算沿用现有 ResizeObserver、MutationObserver（含 `lang`）与字体就绪触发。
- 外框常量来自 Spartan 输入组：边框 2、输入内边距 10 + 6、附加区 −4 + 两枚 24px 按钮与 8px 间距，余量 4 → `ps-2.5 pe-[4.5rem]`；触屏按钮 44px → `pe-[7rem]`。

## 3. 计划

1. 实施：上述三个共享文件、三个页面绑定与占位词条（两份 i18n、三份无本地化英文表）；删去页面里按英文估宽的注释。
2. 测试：`dateRangeSamples` 单测；操作记录页断言内联控件宽度取自实测变量且占位与最长选中值不截断。
3. 验证：`distributed-events` 场景三页 spec、tsc、lint、prettier；`identity` 无本地化形态 tsc 与操作记录 spec；浏览器量中文、英文实际宽度。
4. Codex 代码审查，开 PR，CI 全绿合并。

## 4. 结果

- 三页改由工具栏实测定宽；真实浏览器（md 以上 14px）实测：中文 260px、英文 274px、德文 287px、日文 313px（原写死 288px），均在 12–24rem 内。
- Codex 代码审查一轮通过。
- `distributed-events` 17 个 spec 文件 265 例通过（含新增定宽用例，改回写死宽度时失败）；`identity`（无本地化）tsc、eslint、prettier 与 40 例通过；静态闸门与读取成本通过（`frontend-lists.md` 同篇压缩抵消）。
