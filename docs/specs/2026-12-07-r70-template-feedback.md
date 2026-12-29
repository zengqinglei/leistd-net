# R70 模板前端反馈：设置单位块定宽说明、状态徽章窄列截断

风险档：低。只影响 Template 前端 `app-status-badge` 与 `template/docs/standards/{settings,frontend-ui}.md`。

## 1. 需求与验收

1. 设置单位块默认宽度 `w-20` 不变；规范写明按项目最长单位词条定宽，`w-20` 只够自带短单位。
2. `app-status-badge` 加可选 `truncate`：窄列里单行省略、不撑破容器，完整文本可得；导出档位到变体的对照 `STATUS_TONE_VARIANTS`，组件内部复用。
   - Given 96px 容器与长标签，When 加 `truncate`，Then 徽章不越过容器右缘、文字单行且被截断；截断时可聚焦，悬停提示全文（有原因时提示先给全文再给原因）。
   - Given 无原因、放得下的标签，Then 截断指令禁用提示、不加 Tab 停靠点（有原因时触发按钮照常可聚焦）。
   - Given 粗指针、96px 容器、长标签与长原因，Then 宿主、弹层包装与按钮都不越过容器，文字省略，命中不小于 44px，点按后先给完整状态再给原因。

## 2. 方案

- 宿主与触屏分支的 `hlm-popover` 包装层在 `truncate` 时换 `min-w-0 max-w-full`（宿主否则 `shrink-0`），徽章加 `max-w-full min-w-0 shrink`，文字包进 `truncate` 的 span。
- 无原因：沿用 `appTruncatedTooltip`（仅截断时启用 Tooltip 并加 `tabindex`）。有原因：已是可聚焦按钮，Tooltip 与触屏 Popover 在截断模式下先列全文状态；可访问名称本就含全文。
- 命名取 `STATUS_TONE_VARIANTS`：本仓导出常量用 UPPER_SNAKE（`SETTING_UNITS` 等），原内部名 `TONE_VARIANTS` 加 `STATUS_` 前缀对齐组件。

## 3. 计划

改模板源与 spec → `-Sync` identity-all-features、standalone → 跑 status-badge spec、prettier/eslint → 变异 → 读取成本闸门、check-i18n → Mock 截图对比。

## 4. 结果

- 两形态 status-badge spec 2 文件 14 条通过；prettier/eslint 通过；check-i18n 通过；读取成本 fullstack-crud 70698/70700（基线已超 1，在 `frontend-ui.md` §2.3 压缩措辞抵消，只压缩纯措辞冗余（字重句、圆角注释、页签计数、「必须」），规则不删）。
- 变异：去掉宿主与徽章的 `min-w-0`（无原因分支）→ 截断用例红。
- Codex 审查修订：触屏分支 `hlm-popover` 包装层未收窄（96px 列徽章 187.5px 越界）→ 包装层加 `min-w-0 max-w-full`，补粗指针窄列用例；细指针用例改为文本 Range 按行顶去重计行（省略号单独成矩形）并断言 `text-overflow: ellipsis`，断言提示中完整状态在原因前，短标签断言截断指令 `truncated()` 为假。
  - identity-all-features、standalone：status-badge 2 文件 15 条通过，prettier/eslint 通过。
  - 变异（standalone）：去掉包装层收窄 → 触屏窄列用例红；提示与弹层中完整状态移到原因后 → 细指针有原因用例与触屏用例红；文字 `truncate` 换成 `overflow-hidden` → 3 条省略断言红。
- Codex 复审：触屏用例在顺序断言前先断言弹层含完整状态（缺失时 indexOf=-1 也会通过）。standalone 两文件 15 条通过；变异移除 Popover 中完整状态的模板出口 → 触屏用例红；两形态 prettier 通过。
